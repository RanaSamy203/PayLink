using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PayLink.Api.Modules.Payments.Application;
using PayLink.Api.Modules.Payments.Domain;
using PayLink.Api.Modules.Payments.Infrastructure.Persistence;
using PayLink.Api.Modules.BillerIntegration.Contracts;
using PayLink.Contracts;

namespace PayLink.Api.Modules.Payments;

public sealed record ActorRequest(Guid ActorId, string Reason);
public sealed record PaymentRefundRequest(decimal Amount, Guid ActorId, string Reason);
public sealed record RefundRequestHttp(string Reason);
public sealed record SupportReason(string Reason);
public sealed record SupportDecision(string Reason);
public sealed record TopUpNetCallback(string PaymentRef, string Status, string? ProviderReference, string? Message);

public static class PaymentEndpoints
{
    public static IEndpointRouteBuilder MapPaymentEndpoints(this IEndpointRouteBuilder app)
    {
        var payments = app.MapGroup("/api/payments").WithTags("Payments");

        payments.MapPost("/inquiry", async (InquiryRequest request, PaymentService service, CancellationToken ct) =>
        {
            try
            {
                var result = await service.InquireAsync(request, ct);
                return result.IsSuccess ? Results.Ok(result) : Results.BadRequest(new { error = result.FailureReason });
            }
            catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        payments.MapPost("/", async (ExecutePaymentRequest request, HttpRequest http, PaymentService service, CancellationToken ct) =>
        {
            try
            {
                var payment = await service.ExecuteAsync(request, ct);
                return Results.Ok(ToDto(payment));
            }
            catch (Exception ex) when (ex is ArgumentException or KeyNotFoundException or InvalidOperationException)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        payments.MapGet("/{reference}", async (string reference, PaymentService service, CancellationToken ct) =>
        {
            var payment = await service.LookupAsync(reference, ct);
            return payment is null ? Results.NotFound() : Results.Ok(ToDto(payment));
        });

        payments.MapGet("/{id:guid}", async (Guid id, PaymentService service, CancellationToken ct) =>
        {
            var payment = await service.GetByIdAsync(id, ct);
            return payment is null ? Results.NotFound(new { error = "Payment not found." }) : Results.Ok(ToDto(payment));
        });

        payments.MapPost("/{reference}/refund", async (string reference, PaymentRefundRequest request, PaymentService service, CancellationToken ct) =>
        {
            try
            {
                var payment = await service.RefundAsync(reference, request.Amount, request.ActorId, request.Reason, ct);
                return Results.Ok(ToDto(payment));
            }
            catch (Exception ex) when (ex is ArgumentException or KeyNotFoundException or InvalidOperationException)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapGet("/api/customers/{customerId:guid}/payments",
            async (Guid customerId, PaymentDbContext db, CancellationToken ct) =>
            {
                var rows = await db.Payments
                    .AsNoTracking()
                    .Where(p => p.CustomerId == customerId)
                    .Include(p => p.StatusChanges)
                    .OrderByDescending(p => p.CreatedAt)
                    .ToListAsync(ct);
                return Results.Ok(rows);
            }).WithTags("Payments");

        app.MapPost("/api/callbacks/topupnet",
            async (HttpContext http, PaymentService service, IConfiguration configuration, CancellationToken ct) =>
            {
                http.Request.EnableBuffering();
                http.Request.Body.Position = 0;
                using var reader = new StreamReader(http.Request.Body, leaveOpen: true);
                var body = await reader.ReadToEndAsync(ct);
                http.Request.Body.Position = 0;

                var secret = configuration["Billers:TopUpNet:Secret"] ?? "";
                var keyId = configuration["Billers:TopUpNet:KeyId"] ?? "paylink-dev";
                if (!VerifyTopUpNetCallback(http, body, keyId, secret))
                {
                    return Results.Json(new { error = "Invalid callback signature." }, statusCode: 401);
                }

                TopUpNetCallback? payload;
                try
                {
                    payload = JsonSerializer.Deserialize<TopUpNetCallback>(body, new JsonSerializerOptions(JsonSerializerDefaults.Web));
                }
                catch (JsonException)
                {
                    return Results.BadRequest(new { error = "Invalid callback body." });
                }

                if (payload is null || string.IsNullOrWhiteSpace(payload.PaymentRef))
                {
                    return Results.BadRequest(new { error = "paymentRef is required." });
                }

                var payment = await service.GetByReferenceAsync(payload.PaymentRef, ct);
                if (payment is null)
                {
                    return Results.NotFound(new { error = "Payment not found." });
                }

                var result = payload.Status.Equals("Paid", StringComparison.OrdinalIgnoreCase)
                    ? new BillerPaymentResult { IsSuccess = true, BillerReference = payload.ProviderReference ?? payload.PaymentRef }
                    : new BillerPaymentResult
                    {
                        IsSuccess = false,
                        BillerReference = payload.ProviderReference,
                        FailureReason = payload.Message ?? "TopUpNet reported failure."
                    };
                var applied = await service.ApplyResultAsync(payment, result, "TopUpNet", ct);
                return applied
                    ? Results.Ok(new { status = "applied" })
                    : Results.Ok(new { status = "duplicate-ignored" });
            }).WithTags("Callbacks");

        app.MapPost("/api/payments/{id:guid}/refund-requests",
            async (Guid id, RefundRequestHttp request, PaymentDbContext db, HttpContext http, CancellationToken ct) =>
            {
                var payment = await db.Payments.SingleOrDefaultAsync(p => p.Id == id, ct);
                if (payment is null)
                {
                    return Results.NotFound(new { error = "Payment not found." });
                }
                if (payment.Status != PaymentStatus.Completed)
                {
                    return Results.Json(new { error = "Only completed payments can be refunded." }, statusCode: 422);
                }
                if (await db.RefundRequests.AnyAsync(r => r.PaymentId == id &&
                    (r.Status == "PENDING" || r.Status == "APPROVED"), ct))
                {
                    return Results.Conflict(new { error = "An open refund request already exists." });
                }
                if (string.IsNullOrWhiteSpace(request.Reason))
                {
                    return Results.BadRequest(new { error = "Reason is required." });
                }

                var refund = new PayLink.Api.Modules.Payments.Domain.RefundRequest
                {
                    Id = Guid.NewGuid(),
                    PaymentId = id,
                    RequestedBy = GetActor(http),
                    Reason = request.Reason.Trim(),
                    Status = "PENDING",
                    CreatedAt = DateTimeOffset.UtcNow
                };
                db.RefundRequests.Add(refund);
                await db.SaveChangesAsync(ct);
                return Results.Created($"/api/support/refund-requests/{refund.Id}", refund);
            }).WithTags("Support");

        var support = app.MapGroup("/api/support").WithTags("Support");
        support.MapPost("/customers/{customerId:guid}/block", async (Guid customerId, ActorRequest request, PaymentService service, CancellationToken ct) =>
        {
            await service.BlockCustomerAsync(customerId, request.ActorId, request.Reason, ct);
            return Results.Ok(new { status = "BLOCKED" });
        });
        support.MapPost("/customers/{customerId:guid}/unblock", async (Guid customerId, ActorRequest request, PaymentService service, CancellationToken ct) =>
        {
            await service.UnblockCustomerAsync(customerId, request.ActorId, request.Reason, ct);
            return Results.Ok(new { status = "ACTIVE" });
        });

        support.MapGet("/payments/{reference}", async (string reference, PaymentDbContext db, CancellationToken ct) =>
        {
            var payment = await db.Payments
                .Include(p => p.StatusChanges)
                .SingleOrDefaultAsync(p => p.Reference == reference, ct);
            if (payment is null)
            {
                return Results.NotFound(new { error = "Payment not found." });
            }

            var refunds = await db.RefundRequests
                .Where(r => r.PaymentId == payment.Id)
                .ToListAsync(ct);
            return Results.Ok(new
            {
                payment,
                payment.StatusChanges,
                payment.RetryCount,
                payment.NextRetryAt,
                refundRequests = refunds
            });
        });

        support.MapPut("/customers/{id:guid}/block",
            async (Guid id, SupportReason request, HttpContext http, PaymentDbContext db, IEventBus bus, TimeProvider clock, CancellationToken ct) =>
            {
                if (string.IsNullOrWhiteSpace(request.Reason))
                {
                    return Results.BadRequest(new { error = "Reason is required." });
                }

                db.AccountBlocks.Add(new AccountBlock
                {
                    Id = Guid.NewGuid(),
                    CustomerId = id,
                    BlockedUntil = null,
                    Reason = request.Reason.Trim(),
                    Kind = "MANUAL",
                    CreatedBy = GetActor(http),
                    CreatedAt = clock.GetUtcNow()
                });
                await db.SaveChangesAsync(ct);
                await bus.PublishAsync(new PayLink.Contracts.AdminActionPerformedEvent(
                    Guid.NewGuid(), clock.GetUtcNow().UtcDateTime, GetActor(http),
                    "CUSTOMER_BLOCKED", "customer", id, "", request.Reason), CancellationToken.None);
                return Results.Ok(new { status = "blocked" });
            });

        support.MapPut("/customers/{id:guid}/unblock",
            async (Guid id, SupportReason request, HttpContext http, PaymentDbContext db, IEventBus bus, TimeProvider clock, CancellationToken ct) =>
            {
                if (string.IsNullOrWhiteSpace(request.Reason))
                {
                    return Results.BadRequest(new { error = "Reason is required." });
                }

                var active = await db.AccountBlocks
                    .Where(b => b.CustomerId == id &&
                        (b.BlockedUntil == null || b.BlockedUntil > clock.GetUtcNow()))
                    .ToListAsync(ct);
                foreach (var block in active)
                {
                    block.BlockedUntil = clock.GetUtcNow();
                }
                await db.SaveChangesAsync(ct);
                await bus.PublishAsync(new PayLink.Contracts.AdminActionPerformedEvent(
                    Guid.NewGuid(), clock.GetUtcNow().UtcDateTime, GetActor(http),
                    "CUSTOMER_UNBLOCKED", "customer", id, "", request.Reason), CancellationToken.None);
                return Results.Ok(new { status = "unblocked" });
            });

        support.MapPut("/refund-requests/{id:guid}/approve",
            async (Guid id, SupportDecision request, HttpContext http, PaymentDbContext db, PaymentService service, TimeProvider clock, CancellationToken ct) =>
            {
                var refund = await db.RefundRequests.SingleOrDefaultAsync(r => r.Id == id, ct);
                if (refund is null)
                {
                    return Results.NotFound(new { error = "Refund request not found." });
                }
                if (refund.Status != "PENDING")
                {
                    return Results.Conflict(new { error = "Refund request is already decided." });
                }

                var payment = await db.Payments.SingleAsync(p => p.Id == refund.PaymentId, ct);
                await service.RefundAsync(payment.Reference, payment.Total, GetActor(http), request.Reason, ct);
                refund.Status = "APPROVED";
                refund.DecidedBy = GetActor(http);
                refund.DecisionReason = request.Reason;
                refund.DecidedAt = clock.GetUtcNow();
                await db.SaveChangesAsync(ct);
                return Results.Ok(refund);
            });

        support.MapPut("/refund-requests/{id:guid}/reject",
            async (Guid id, SupportDecision request, HttpContext http, PaymentDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var refund = await db.RefundRequests.SingleOrDefaultAsync(r => r.Id == id, ct);
                if (refund is null)
                {
                    return Results.NotFound(new { error = "Refund request not found." });
                }
                if (refund.Status != "PENDING")
                {
                    return Results.Conflict(new { error = "Refund request is already decided." });
                }

                refund.Status = "REJECTED";
                refund.DecidedBy = GetActor(http);
                refund.DecisionReason = request.Reason;
                refund.DecidedAt = clock.GetUtcNow();
                await db.SaveChangesAsync(ct);
                return Results.Ok(refund);
            });

        support.MapGet("/audit-log",
            async (Guid? entityId, int take, PaymentDbContext db, CancellationToken ct) =>
            {
                take = take is <= 0 or > 500 ? 100 : take;
                var query = db.AuditLog.AsQueryable();
                if (entityId.HasValue)
                {
                    query = query.Where(a => a.EntityId == entityId.Value);
                }
                var rows = await query
                    .OrderByDescending(a => a.OccurredAt)
                    .Take(take)
                    .ToListAsync(ct);
                return Results.Ok(rows);
            });

        return app;
    }

    private static Guid GetActor(HttpContext http)
        => Guid.TryParse(http.Request.Headers["X-Actor-Id"], out var actor)
            ? actor
            : Guid.Empty;

    private static bool VerifyTopUpNetCallback(HttpContext http, string body, string expectedKeyId, string secret)
    {
        if (string.IsNullOrWhiteSpace(secret))
        {
            return false;
        }

        var keyId = http.Request.Headers["X-TopUpNet-KeyId"].ToString();
        var signature = http.Request.Headers["X-TopUpNet-Signature"].ToString();
        if (!string.Equals(keyId, expectedKeyId, StringComparison.Ordinal))
        {
            return false;
        }

        var hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body));
        var expected = Convert.ToHexString(hash).ToLowerInvariant();
        var suppliedBytes = Encoding.UTF8.GetBytes(signature);
        var expectedBytes = Encoding.UTF8.GetBytes(expected);
        return suppliedBytes.Length == expectedBytes.Length &&
            CryptographicOperations.FixedTimeEquals(suppliedBytes, expectedBytes);
    }

    private static object ToDto(Payment payment) => new
    {
        payment.Id,
        payment.Reference,
        payment.CustomerId,
        payment.AgentId,
        payment.ServiceId,
        payment.Amount,
        payment.Fee,
        payment.Total,
        Status = payment.Status.ToString().ToUpperInvariant(),
        payment.BillerReference,
        payment.FailureReason,
        payment.RetryCount,
        payment.NextRetryAt,
        payment.CreatedAt,
        payment.UpdatedAt
    };
}
