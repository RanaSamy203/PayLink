using PayLink.Contracts;

namespace PayLink.Api;

public sealed record DevPaymentRequest(
    string Reference,
    string CustomerPhone = "01012345678",
    string BillerCode = "ELECTROCO",
    decimal Amount = 100.00m,
    decimal Fee = 2.50m,
    string? Reason = null,
    Guid? EventId = null,
    Guid? PaymentId = null,
    Guid? CustomerId = null);

/// <summary>
/// Development only. Publishes sample payment events so Notifications and Reconciliation can be tried
/// before the Payment Processing module publishes real ones. Send the same EventId twice to test duplicates.
/// </summary>
public static class DevEventsEndpoints
{
    public static IEndpointRouteBuilder MapDevEventEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/dev/events").WithTags("Dev only: publish sample events");

        group.MapPost("/payment-completed", async (DevPaymentRequest request, IEventBus bus, TimeProvider clock, CancellationToken ct) =>
        {
            var evt = new PaymentCompletedEvent(
                request.EventId ?? Guid.NewGuid(),
                clock.GetUtcNow().UtcDateTime,
                request.PaymentId ?? Guid.NewGuid(),
                request.Reference,
                request.CustomerId ?? Guid.NewGuid(),
                request.CustomerPhone,
                request.BillerCode,
                request.Amount,
                request.Fee);
            await bus.PublishAsync(evt, ct);
            return Results.Ok(new { evt.EventId, evt.PaymentId, evt.Reference });
        });

        group.MapPost("/payment-failed", async (DevPaymentRequest request, IEventBus bus, TimeProvider clock, CancellationToken ct) =>
        {
            var evt = new PaymentFailedEvent(
                request.EventId ?? Guid.NewGuid(),
                clock.GetUtcNow().UtcDateTime,
                request.PaymentId ?? Guid.NewGuid(),
                request.Reference,
                request.CustomerId ?? Guid.NewGuid(),
                request.CustomerPhone,
                request.BillerCode,
                request.Amount,
                request.Reason ?? "The biller refused the payment");
            await bus.PublishAsync(evt, ct);
            return Results.Ok(new { evt.EventId, evt.PaymentId, evt.Reference });
        });

        group.MapPost("/payment-unknown", async (DevPaymentRequest request, IEventBus bus, TimeProvider clock, CancellationToken ct) =>
        {
            var evt = new PaymentUnknownEvent(
                request.EventId ?? Guid.NewGuid(),
                clock.GetUtcNow().UtcDateTime,
                request.PaymentId ?? Guid.NewGuid(),
                request.Reference,
                request.CustomerId ?? Guid.NewGuid(),
                request.CustomerPhone,
                request.BillerCode,
                request.Amount);
            await bus.PublishAsync(evt, ct);
            return Results.Ok(new { evt.EventId, evt.PaymentId, evt.Reference });
        });

        return app;
    }
}
