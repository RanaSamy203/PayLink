using Microsoft.EntityFrameworkCore;

namespace PayLink.Api.Modules.Finance;

public sealed class AuditLogRepository(FinanceDbContext db)
{
    public async Task AppendAsync(AuditLog entry, CancellationToken ct = default)
    {
        if (await db.AuditLogs.AnyAsync(x => x.EventId == entry.EventId, ct))
        {
            return;
        }

        db.AuditLogs.Add(entry);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            if (!await db.AuditLogs.AsNoTracking().AnyAsync(x => x.EventId == entry.EventId, ct))
            {
                throw;
            }
        }
    }
}
