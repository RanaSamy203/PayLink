using PayLink.Api.Modules.Payments.Application;
using PayLink.Api.Modules.Payments.Domain;

namespace PayLink.Api.Modules.Payments;

public sealed record ActorRequest(Guid ActorId, string Reason);
public sealed record RefundRequest(decimal Amount, Guid ActorId, string Reason);

public static class PaymentEndpoints
{
    public static IEndpointRouteBuilder MapPaymentEndpoints(this IEndpointRouteBuilder app)
    {
        var payments = app.MapGroup("/api/payments").WithTags("Payments");

        payments.MapPost("/inquiries", async (InquiryRequest request, PaymentService service, CancellationToken ct) =>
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

        payments.MapPost("/{reference}/refund", async (string reference, RefundRequest request, PaymentService service, CancellationToken ct) =>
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

        return app;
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
