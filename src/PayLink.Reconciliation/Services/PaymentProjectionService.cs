using Microsoft.EntityFrameworkCore;
using PayLink.Reconciliation.Domain;
using PayLink.Reconciliation.Persistence;

namespace PayLink.Reconciliation.Services;

/// <summary>
/// Keeps Reconciliation's copy of the payments up to date from the payment events.
/// A repeated EventId is ignored, and an event older than the last one seen is ignored (events can arrive out of order).
/// </summary>
public sealed class PaymentProjectionService(ReconciliationDbContext db, TimeProvider clock, ILogger<PaymentProjectionService> logger)
{
    public const string Consumer = "reconciliation";

    public async Task<bool> ApplyAsync(Guid eventId, DateTime occurredAt, string reference, string billerCode, decimal amount, SnapshotStatus status, CancellationToken ct = default)
    {
        if (await db.ProcessedEvents.AnyAsync(p => p.Consumer == Consumer && p.EventId == eventId, ct))
        {
            logger.LogInformation("Event {EventId} was already handled; ignored", eventId);
            return false;
        }

        var snapshot = await db.PaymentSnapshots.FindAsync(new object[] { reference }, ct);
        if (snapshot is null)
        {
            db.PaymentSnapshots.Add(new PaymentSnapshot
            {
                Reference = reference,
                BillerCode = billerCode.ToUpperInvariant(),
                Amount = amount,
                Status = status,
                PaymentDate = CairoTime.DateOf(occurredAt),
                LastEventAt = occurredAt,
            });
        }
        else if (occurredAt >= snapshot.LastEventAt)
        {
            snapshot.Status = status;
            snapshot.Amount = amount;
            snapshot.LastEventAt = occurredAt;
        }

        db.ProcessedEvents.Add(new ProcessedEvent { Consumer = Consumer, EventId = eventId, ProcessedAt = clock.GetUtcNow().UtcDateTime });

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            logger.LogWarning(ex, "Event {EventId} was handled by another worker; ignored", eventId);
            return false;
        }

        return true;
    }
}
