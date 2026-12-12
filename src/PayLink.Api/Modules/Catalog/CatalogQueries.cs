using Microsoft.EntityFrameworkCore;
using PayLink.Contracts;

namespace PayLink.Api.Modules.Catalog;

/// <summary>Read side of the Biller Catalog. This is the only class other modules use (through IBillerCatalog).</summary>
public sealed class CatalogQueries(CatalogDbContext db) : IBillerCatalog
{
    public async Task<IReadOnlyList<BillerServiceInfo>> GetActiveServicesAsync(CancellationToken ct = default)
    {
        var services = await db.BillerServices
            .AsNoTracking()
            .Include(s => s.Biller)
            .Include(s => s.InputFields)
            .Where(s => s.Active && s.Biller.Active)
            .OrderBy(s => s.Name)
            .ToListAsync(ct);

        return services.Select(CatalogMapper.ToInfo).ToList();
    }

    public async Task<BillerServiceInfo?> GetServiceAsync(Guid serviceId, CancellationToken ct = default)
    {
        var service = await db.BillerServices
            .AsNoTracking()
            .Include(s => s.Biller)
            .Include(s => s.InputFields)
            .Where(s => s.Id == serviceId && s.Active && s.Biller.Active)
            .FirstOrDefaultAsync(ct);

        return service is null ? null : CatalogMapper.ToInfo(service);
    }
}
