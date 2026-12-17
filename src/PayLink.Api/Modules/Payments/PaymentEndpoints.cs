using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using PayLink.Api.Modules.BillerIntegration;
using PayLink.Api.Modules.BillerIntegration.Adapters.TopUpNet;
using PayLink.Api.Modules.Payments.Domain;
using PayLink.Api.Modules.Payments.Infrastructure.Persistence;
using PayLink.Api.Modules.Payments.Ports;
using PayLink.Contracts;

namespace PayLink.Api.Modules.Payments;

public sealed record InquiryHttpRequest(Guid ServiceId, Guid CustomerId, string BillAccountRef);
public sealed record PayHttpRequest(Guid CustomerId, Guid ServiceId, string BillAccountRef, decimal Amount, Guid? AgentId);
public sealed record RefundRequestHttp(string Reason);
public sealed record SupportReason(string Reason);
public sealed record SupportDecision(string Reason);

public static class PaymentEndpoints
{
    public static IEndpointRouteBuilder MapPaymentEndpoints(this IEndpointRouteBuilder app)
    {
        var payments = app.MapGroup("/api/payments").WithTags("Payments");

        payments.MapPost("/inquiry", async (InquiryHttpRequest request, PaymentService service, CancellationToken ct) =>
            await MapResultAsync(async () => Results.Ok(await service.InquireAsync(
                new BillInquiryRequest(request.ServiceId, request.CustomerId, request.BillAccountRef), ct))));

        payments.MapPost("/", async (PayHttpRequest request, HttpContext http, PaymentService service, CancellationToken ct) =>
        {
            if (!http.Request.Headers.TryGetValue("Idempotency-Key", out var key) ||
                string.IsNullOrWhiteSpace(key))
                return Results.BadRequest(new { error = "Idempotency-Key is required." });

            return await MapResultAsync(async () =>
            {
                var result = await service.SubmitAsync(new PaymentRequest(
                    request.ServiceId, request.CustomerId, request.AgentId, request.BillAccountRef,
                    request.Amount, key.ToString()), CancellationToken.None);
                var statusCode = result.Payment.Status switch
                {
                    PaymentStatus.Completed => 200,
                    PaymentStatus.SentToBiller or PaymentStatus.Unknown => 202,
                    PaymentStatus.Rejected or PaymentStatus.Failed or PaymentStatus.Refunded => 422,
                    _ => 202
                };
                return Results.Json(new
                {
                    id = result.Payment.Id,
                    reference = result.Payment.Reference,
                    status = result.Payment.Status.ToString().ToUpperInvariant(),
                    reason = result.Payment.FailureReason,
                    replayed = result.Replay
                }, statusCode: statusCode);
            });
        });

        payments.MapGet("/{id:guid}", async (Guid id, PaymentService service, CancellationToken ct) =>
        {
            var payment = await service.GetByIdAsync(id, ct);
            return payment is null
                ? Results.NotFound(new { error = "Payment not found." })
                : Results.Ok(payment);
        });

        app.MapGet("/api/customers/{customerId:guid}/payments",
            () => Results.Ok(Array.Empty<object>())).WithTags("Payments");

        app.MapPost("/api/callbacks/topupnet", async (
            HttpContext http,
            PaymentService service,
            IOptions<BillerOptions> billerOptions,
            ILoggerFactory loggerFactory,
            CancellationToken ct) =>
        {
            http.Request.EnableBuffering();
            http.Request.Body.Position = 0;
            using var reader = new StreamReader(http.Request.Body, leaveOpen: true);
            var body = await reader.ReadToEndAsync(ct);
            http.Request.Body.Position = 0;

            var keyId = http.Request.Headers["X-TopUpNet-KeyId"].ToString();
            var signature = http.Request.Headers["X-TopUpNet-Signature"].ToString();
            if (!TopUpNetAdapter.VerifyCallback(body, keyId, signature, billerOptions.Value.TopUpNet))
                return Results.Json(new { error = "Invalid callback signature." }, statusCode: 401);

            CallbackPayload? payload;
            try
            {
                payload = JsonSerializer.Deserialize<CallbackPayload>(body, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });
            }
            catch
            {
                return Results.BadRequest(new { error = "Invalid callback body." });
            }

            if (payload is null || string.IsNullOrWhiteSpace(payload.PaymentRef))
                return Results.BadRequest(new { error = "paymentRef is required." });

            var payment = await service.GetByReferenceAsync(payload.PaymentRef, CancellationToken.None);
            if (payment is null)
                return Results.NotFound(new { error = "Payment not found." });

            var result = payload.Status.Equals("Paid", StringComparison.OrdinalIgnoreCase)
                ? BillerIntegration.Contracts.BillerPaymentResult.Success(payload.ProviderReference ?? payload.PaymentRef)
                : BillerIntegration.Contracts.BillerPaymentResult.Declined(payload.Message ?? "TopUpNet reported failure.");
            var applied = await service.ApplyResultAsync(payment, result, "TopUpNet");
            if (!applied)
            {
                loggerFactory.CreateLogger("TopUpNetCallback").LogWarning(
                    "Duplicate or late TopUpNet callback ignored for {Reference}", payload.PaymentRef);
                return Results.Ok(new { status = "duplicate-ignored" });
            }
            return Results.Ok(new { status = "applied" });
        }).WithTags("Callbacks");

        app.MapPost("/api/payments/{id:guid}/refund-requests", async (
            Guid id,
            RefundRequestHttp request,
            PaymentDbContext db,
            HttpContext http,
            CancellationToken ct) =>
        {
            var payment = await db.Payments.SingleOrDefaultAsync(p => p.Id == id, ct);
            if (payment is null)
                return Results.NotFound(new { error = "Payment not found." });
            if (payment.Status != PaymentStatus.Completed)
                return Results.Json(new { error = "Only completed payments can be refunded." }, statusCode: 422);
            if (await db.RefundRequests.AnyAsync(r => r.PaymentId == id &&
                (r.Status == "PENDING" || r.Status == "APPROVED"), ct))
                return Results.Conflict(new { error = "An open refund request already exists." });
            if (string.IsNullOrWhiteSpace(request.Reason))
                return Results.BadRequest(new { error = "Reason is required." });

            var refund = new RefundRequest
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
        support.MapGet("/payments/{reference}", async (string reference, PaymentDbContext db, CancellationToken ct) =>
        {
            var payment = await db.Payments.Include(p => p.StatusChanges)
                .SingleOrDefaultAsync(p => p.Reference == reference, ct);
            if (payment is null)
                return Results.NotFound(new { error = "Payment not found." });
            var refunds = await db.RefundRequests.Where(r => r.PaymentId == payment.Id).ToListAsync(ct);
            return Results.Ok(new
            {
                payment,
                payment.StatusChanges,
                payment.RetryCount,
                payment.NextRetryAt,
                refundRequests = refunds
            });
        });

        support.MapPut("/customers/{id:guid}/block", async (
            Guid id, SupportReason request, HttpContext http, PaymentDbContext db, IEventBus bus, TimeProvider clock, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Reason))
                return Results.BadRequest(new { error = "Reason is required." });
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
            await bus.PublishAsync(new AdminActionPerformedEvent(
                Guid.NewGuid(), clock.GetUtcNow().UtcDateTime, GetActor(http),
                "CUSTOMER_BLOCKED", "customer", id, "", request.Reason), CancellationToken.None);
            return Results.Ok(new { status = "blocked" });
        });

        support.MapPut("/customers/{id:guid}/unblock", async (
            Guid id, SupportReason request, HttpContext http, PaymentDbContext db, IEventBus bus, TimeProvider clock, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Reason))
                return Results.BadRequest(new { error = "Reason is required." });
            var active = await db.AccountBlocks.Where(b => b.CustomerId == id &&
                (b.BlockedUntil == null || b.BlockedUntil > clock.GetUtcNow())).ToListAsync(ct);
            foreach (var block in active)
                block.BlockedUntil = clock.GetUtcNow();
            await db.SaveChangesAsync(ct);
            await bus.PublishAsync(new AdminActionPerformedEvent(
                Guid.NewGuid(), clock.GetUtcNow().UtcDateTime, GetActor(http),
                "CUSTOMER_UNBLOCKED", "customer", id, "", request.Reason), CancellationToken.None);
            return Results.Ok(new { status = "unblocked" });
        });

        support.MapPut("/refund-requests/{id:guid}/approve", async (
            Guid id, SupportDecision request, HttpContext http, PaymentDbContext db,
            IRefundWallet refunds, IEventBus bus, TimeProvider clock, CancellationToken ct) =>
        {
            var refund = await db.RefundRequests.SingleOrDefaultAsync(r => r.Id == id, ct);
            if (refund is null)
                return Results.NotFound(new { error = "Refund request not found." });
            if (refund.Status != "PENDING")
                return Results.Conflict(new { error = "Refund request is already decided." });
            var payment = await db.Payments.SingleAsync(p => p.Id == refund.PaymentId, ct);
            var completed = await refunds.RefundAsync(payment.Id, payment.Total, refund.Id, CancellationToken.None);
            if (!completed)
                return Results.Json(new { status = "PENDING", error = "wallet refund not available yet" }, statusCode: 501);
            refund.Status = "APPROVED";
            refund.DecidedBy = GetActor(http);
            refund.DecisionReason = request.Reason;
            refund.DecidedAt = clock.GetUtcNow();
            await db.SaveChangesAsync(ct);
            await bus.PublishAsync(new AdminActionPerformedEvent(
                Guid.NewGuid(), clock.GetUtcNow().UtcDateTime, GetActor(http),
                "REFUND_APPROVED", "refund_request", refund.Id, $"payment={payment.Id}", request.Reason), CancellationToken.None);
            return Results.Ok(refund);
        });

        support.MapPut("/refund-requests/{id:guid}/reject", async (
            Guid id, SupportDecision request, HttpContext http, PaymentDbContext db,
            IEventBus bus, TimeProvider clock, CancellationToken ct) =>
        {
            var refund = await db.RefundRequests.SingleOrDefaultAsync(r => r.Id == id, ct);
            if (refund is null)
                return Results.NotFound(new { error = "Refund request not found." });
            if (refund.Status != "PENDING")
                return Results.Conflict(new { error = "Refund request is already decided." });
            refund.Status = "REJECTED";
            refund.DecidedBy = GetActor(http);
            refund.DecisionReason = request.Reason;
            refund.DecidedAt = clock.GetUtcNow();
            await db.SaveChangesAsync(ct);
            await bus.PublishAsync(new AdminActionPerformedEvent(
                Guid.NewGuid(), clock.GetUtcNow().UtcDateTime, GetActor(http),
                "REFUND_REJECTED", "refund_request", refund.Id, "", request.Reason), CancellationToken.None);
            return Results.Ok(refund);
        });

        support.MapGet("/audit-log", async (Guid? entityId, int take, PaymentDbContext db, CancellationToken ct) =>
        {
            take = take is <= 0 or > 500 ? 100 : take;
            var query = db.AuditLog.AsQueryable();
            if (entityId.HasValue)
                query = query.Where(a => a.EntityId == entityId.Value);
            var rows = await query.OrderByDescending(a => a.OccurredAt).Take(take).ToListAsync(ct);
            return Results.Ok(rows);
        });

        return app;
    }

    public sealed record CallbackPayload(
        string PaymentRef,
        string Status,
        string? ProviderReference,
        string? Message);

    private static async Task<IResult> MapResultAsync(Func<Task<IResult>> action)
    {
        try
        {
            return await action();
        }
        catch (PaymentException ex)
        {
            return Results.Json(new { error = ex.Message }, statusCode: ex.StatusCode);
        }
    }

    private static Guid GetActor(HttpContext http)
    {
        return Guid.TryParse(http.Request.Headers["X-Actor-Id"], out var actor)
            ? actor
            : Guid.Empty;
    }
}
