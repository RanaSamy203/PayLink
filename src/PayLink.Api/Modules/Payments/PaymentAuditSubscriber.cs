using Microsoft.EntityFrameworkCore;
using PayLink.Api.Modules.Payments.Domain;
using PayLink.Api.Modules.Payments.Infrastructure.Persistence;
using PayLink.Contracts;

namespace PayLink.Api.Modules.Payments;

public sealed class PaymentAuditSubscriber(
    IEventBus bus,
    IServiceScopeFactory scopes,
    ILogger<PaymentAuditSubscriber> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await SubscribeAsync<PaymentCompletedEvent>(stoppingToken, (e, db) => RecordAsync(
            db, e.EventId, e.OccurredAt, null, "PAYMENT_COMPLETED", "payment", e.PaymentId,
            $"reference={e.Reference}; amount={e.Amount:F2}", ""));
        await SubscribeAsync<PaymentFailedEvent>(stoppingToken, (e, db) => RecordAsync(
            db, e.EventId, e.OccurredAt, null, "PAYMENT_FAILED", "payment", e.PaymentId,
            $"reference={e.Reference}; amount={e.Amount:F2}", e.Reason));
        await SubscribeAsync<PaymentUnknownEvent>(stoppingToken, (e, db) => RecordAsync(
            db, e.EventId, e.OccurredAt, null, "PAYMENT_UNKNOWN", "payment", e.PaymentId,
            $"reference={e.Reference}; amount={e.Amount:F2}", "Biller result is unknown."));
        await SubscribeAsync<AdminActionPerformedEvent>(stoppingToken, (e, db) => RecordAsync(
            db, e.EventId, e.OccurredAt, e.ActorId, e.Action, e.EntityType, e.EntityId, e.Details, e.Reason));
        await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken);
    }

    private async Task SubscribeAsync<TEvent>(
        CancellationToken stoppingToken,
        Func<TEvent, PaymentDbContext, Task> handler)
        where TEvent : IntegrationEvent
    {
        await bus.SubscribeAsync<TEvent>("payments-api-audit",
            async (evt, ct) =>
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<PaymentDbContext>();
                await handler(evt, db);
            }, stoppingToken);
    }

    private async Task RecordAsync(
        PaymentDbContext db,
        Guid eventId,
        DateTime occurredAt,
        Guid? actorId,
        string action,
        string entityType,
        Guid entityId,
        string details,
        string reason)
    {
        try
        {
            if (await db.AuditLog.AnyAsync(a => a.Id == eventId))
                return;
            db.AuditLog.Add(new PaymentAuditLog
            {
                Id = eventId,
                OccurredAt = occurredAt,
                ActorId = actorId,
                Action = action,
                EntityType = entityType,
                EntityId = entityId,
                Details = details,
                Reason = reason
            });
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (DbUpdateException ex)
        {
            logger.LogInformation(ex, "Duplicate payment audit EventId {EventId} ignored.", eventId);
        }
    }
}
