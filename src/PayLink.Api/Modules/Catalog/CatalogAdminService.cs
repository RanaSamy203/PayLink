using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PayLink.Contracts;

namespace PayLink.Api.Modules.Catalog;

/// <summary>Write side of the Biller Catalog (FR-6). Every change publishes an AdminActionPerformedEvent for the audit log.</summary>
public sealed class CatalogAdminService(CatalogDbContext db, IEventBus bus, TimeProvider clock, ILogger<CatalogAdminService> logger)
{
    public async Task<IReadOnlyList<BillerDto>> ListBillersAsync(CancellationToken ct = default)
    {
        var billers = await db.Billers
            .AsNoTracking()
            .Include(b => b.Services).ThenInclude(s => s.InputFields)
            .OrderBy(b => b.Name)
            .ToListAsync(ct);

        return billers.Select(CatalogMapper.ToDto).ToList();
    }

    public async Task<BillerDto> CreateBillerAsync(BillerRequest request, Guid actorId, CancellationToken ct = default)
    {
        var normalized = request with
        {
            Code = (request.Code ?? string.Empty).Trim().ToUpperInvariant(),
            Name = (request.Name ?? string.Empty).Trim(),
            BaseUrl = (request.BaseUrl ?? string.Empty).Trim(),
        };
        ThrowIfInvalid(CatalogValidator.ValidateBiller(normalized));

        if (await db.Billers.AnyAsync(b => b.Code == normalized.Code, ct))
        {
            throw new CatalogException(CatalogErrorKind.Conflict, $"A biller with code '{normalized.Code}' already exists.");
        }

        var biller = new Biller
        {
            Id = Guid.NewGuid(),
            Code = normalized.Code,
            Name = normalized.Name,
            Protocol = normalized.Protocol,
            BaseUrl = normalized.BaseUrl,
            TimeoutSeconds = normalized.TimeoutSeconds,
            Active = true,
        };
        db.Billers.Add(biller);
        await db.SaveChangesAsync(ct);

        await AuditAsync(actorId, "BILLER_CREATED", "biller", biller.Id, $"code={biller.Code}; protocol={biller.Protocol}", request.Reason, ct);
        return CatalogMapper.ToDto(biller);
    }

    public async Task<BillerDto> UpdateBillerAsync(Guid billerId, BillerUpdateRequest request, Guid actorId, CancellationToken ct = default)
    {
        var normalized = request with
        {
            Name = (request.Name ?? string.Empty).Trim(),
            BaseUrl = (request.BaseUrl ?? string.Empty).Trim(),
        };
        ThrowIfInvalid(CatalogValidator.ValidateBillerUpdate(normalized));

        var biller = await LoadBillerAsync(billerId, ct);
        biller.Name = normalized.Name;
        biller.Protocol = normalized.Protocol;
        biller.BaseUrl = normalized.BaseUrl;
        biller.TimeoutSeconds = normalized.TimeoutSeconds;
        await db.SaveChangesAsync(ct);

        await AuditAsync(actorId, "BILLER_UPDATED", "biller", biller.Id, $"code={biller.Code}; protocol={biller.Protocol}; timeout={biller.TimeoutSeconds}", request.Reason, ct);
        return CatalogMapper.ToDto(biller);
    }

    public async Task<BillerDto> SetBillerActiveAsync(Guid billerId, StatusRequest request, Guid actorId, CancellationToken ct = default)
    {
        RequireReason(request.Reason);
        var biller = await LoadBillerAsync(billerId, ct);

        if (biller.Active != request.Active)
        {
            biller.Active = request.Active;
            await db.SaveChangesAsync(ct);
            await AuditAsync(actorId, request.Active ? "BILLER_ENABLED" : "BILLER_DISABLED", "biller", biller.Id, $"code={biller.Code}", request.Reason, ct);
        }

        return CatalogMapper.ToDto(biller);
    }

    public async Task<ServiceDto> CreateServiceAsync(Guid billerId, ServiceRequest request, Guid actorId, CancellationToken ct = default)
    {
        var biller = await LoadBillerAsync(billerId, ct);
        var normalized = request with { Name = (request.Name ?? string.Empty).Trim() };
        ThrowIfInvalid(CatalogValidator.ValidateService(normalized, biller.Protocol));

        var service = new BillerService
        {
            Id = Guid.NewGuid(),
            BillerId = biller.Id,
            Name = normalized.Name,
            Category = normalized.Category,
            MinAmount = normalized.MinAmount,
            MaxAmount = normalized.MaxAmount,
            SupportsInquiry = normalized.SupportsInquiry,
            FeeRuleId = normalized.FeeRuleId,
            Active = true,
            InputFields = ToFields(normalized),
        };
        db.BillerServices.Add(service);
        await db.SaveChangesAsync(ct);

        await AuditAsync(actorId, "SERVICE_CREATED", "biller_service", service.Id, $"biller={biller.Code}; name={service.Name}", request.Reason, ct);
        return CatalogMapper.ToDto(service);
    }

    public async Task<ServiceDto> UpdateServiceAsync(Guid serviceId, ServiceRequest request, Guid actorId, CancellationToken ct = default)
    {
        var service = await LoadServiceAsync(serviceId, ct);
        var normalized = request with { Name = (request.Name ?? string.Empty).Trim() };
        ThrowIfInvalid(CatalogValidator.ValidateService(normalized, service.Biller.Protocol));

        service.Name = normalized.Name;
        service.Category = normalized.Category;
        service.MinAmount = normalized.MinAmount;
        service.MaxAmount = normalized.MaxAmount;
        service.SupportsInquiry = normalized.SupportsInquiry;
        service.FeeRuleId = normalized.FeeRuleId;
        service.InputFields.Clear();
        service.InputFields.AddRange(ToFields(normalized, service.Id));
        await db.SaveChangesAsync(ct);

        await AuditAsync(actorId, "SERVICE_UPDATED", "biller_service", service.Id, $"biller={service.Biller.Code}; name={service.Name}", request.Reason, ct);
        return CatalogMapper.ToDto(service);
    }

    public async Task<ServiceDto> SetServiceActiveAsync(Guid serviceId, StatusRequest request, Guid actorId, CancellationToken ct = default)
    {
        RequireReason(request.Reason);
        var service = await LoadServiceAsync(serviceId, ct);

        if (service.Active != request.Active)
        {
            service.Active = request.Active;
            await db.SaveChangesAsync(ct);
            await AuditAsync(actorId, request.Active ? "SERVICE_ENABLED" : "SERVICE_DISABLED", "biller_service", service.Id, $"biller={service.Biller.Code}; name={service.Name}", request.Reason, ct);
        }

        return CatalogMapper.ToDto(service);
    }

    private static List<ServiceInputField> ToFields(ServiceRequest request, Guid? serviceId = null) =>
        (request.InputFields ?? [])
            .Select(f => new ServiceInputField
            {
                Id = Guid.NewGuid(),
                ServiceId = serviceId ?? Guid.Empty,
                Name = f.Name,
                Label = f.Label.Trim(),
                ValidationRegex = string.IsNullOrWhiteSpace(f.ValidationRegex) ? null : f.ValidationRegex,
                Required = f.Required,
            })
            .ToList();

    private static void ThrowIfInvalid(List<string> errors)
    {
        if (errors.Count > 0)
        {
            throw new CatalogException(CatalogErrorKind.Validation, "The request is not valid.", errors);
        }
    }

    private static void RequireReason(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new CatalogException(CatalogErrorKind.Validation, "The request is not valid.", ["A reason is required (it is written to the audit log)."]);
        }
    }

    private async Task<Biller> LoadBillerAsync(Guid billerId, CancellationToken ct) =>
        await db.Billers
            .Include(b => b.Services).ThenInclude(s => s.InputFields)
            .FirstOrDefaultAsync(b => b.Id == billerId, ct)
        ?? throw new CatalogException(CatalogErrorKind.NotFound, $"Biller {billerId} was not found.");

    private async Task<BillerService> LoadServiceAsync(Guid serviceId, CancellationToken ct) =>
        await db.BillerServices
            .Include(s => s.Biller)
            .Include(s => s.InputFields)
            .FirstOrDefaultAsync(s => s.Id == serviceId, ct)
        ?? throw new CatalogException(CatalogErrorKind.NotFound, $"Service {serviceId} was not found.");

    private async Task AuditAsync(Guid actorId, string action, string entityType, Guid entityId, string details, string? reason, CancellationToken ct)
    {
        var auditEvent = new AdminActionPerformedEvent(
            Guid.NewGuid(),
            clock.GetUtcNow().UtcDateTime,
            actorId,
            action,
            entityType,
            entityId,
            details,
            string.IsNullOrWhiteSpace(reason) ? "Catalog administration" : reason);

        try
        {
            await bus.PublishAsync(auditEvent, ct);
        }
        catch (Exception ex)
        {
            // The change is already saved. Known limitation (see the ADR on events): an outbox table would remove this gap.
            logger.LogError(ex, "Could not publish audit event {Action} for {EntityType} {EntityId}", action, entityType, entityId);
        }
    }
}
