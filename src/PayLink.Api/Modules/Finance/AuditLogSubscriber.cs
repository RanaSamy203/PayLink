using Microsoft.Extensions.DependencyInjection;
using PayLink.Contracts;

namespace PayLink.Api.Modules.Finance;

public sealed class AuditLogSubscriber(IEventBus bus, IServiceScopeFactory scopes) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await bus.SubscribeAsync<AdminActionPerformedEvent>("finance-audit", HandleAdminActionAsync, stoppingToken);
        await bus.SubscribeAsync<PaymentCompletedEvent>("finance-audit", HandleCompletedAsync, stoppingToken);
        await bus.SubscribeAsync<PaymentFailedEvent>("finance-audit", HandleFailedAsync, stoppingToken);
        await bus.SubscribeAsync<PaymentUnknownEvent>("finance-audit", HandleUnknownAsync, stoppingToken);
    }

    private Task HandleAdminActionAsync(AdminActionPerformedEvent e, CancellationToken ct) =>
        AppendAsync(ToEntry(e.EventId, e.OccurredAt, e.ActorId, e.Action, e.EntityType, e.EntityId, e.Details, e.Reason), ct);

    private Task HandleCompletedAsync(PaymentCompletedEvent e, CancellationToken ct) =>
        AppendAsync(ToEntry(e.EventId, e.OccurredAt, Guid.Empty, "PAYMENT_COMPLETED", "payment", e.PaymentId,
            $"reference={e.Reference}; amount={e.Amount}; fee={e.Fee}", "Biller confirmed payment"), ct);

    private Task HandleFailedAsync(PaymentFailedEvent e, CancellationToken ct) =>
        AppendAsync(ToEntry(e.EventId, e.OccurredAt, Guid.Empty,
            e.BillerCode == "REFUND" ? "PAYMENT_REFUNDED" : "PAYMENT_FAILED",
            "payment", e.PaymentId, $"reference={e.Reference}; amount={e.Amount}", e.Reason), ct);

    private Task HandleUnknownAsync(PaymentUnknownEvent e, CancellationToken ct) =>
        AppendAsync(ToEntry(e.EventId, e.OccurredAt, Guid.Empty, "PAYMENT_PENDING", "payment", e.PaymentId,
            $"reference={e.Reference}; amount={e.Amount}", "Biller outcome is pending"), ct);

    private async Task AppendAsync(AuditLog entry, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<AuditLogRepository>().AppendAsync(entry, ct);
                return;
            }
            catch (Exception) when (attempt < 3)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(100 * attempt), ct);
            }
        }
    }

    private static AuditLog ToEntry(Guid eventId, DateTime occurredAt, Guid actorId, string action,
        string entityType, Guid entityId, string details, string reason) =>
        new()
        {
            Id = Guid.NewGuid(),
            EventId = eventId,
            ActorId = actorId,
            OccurredAt = occurredAt,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            Details = details,
            Reason = reason
        };
}
