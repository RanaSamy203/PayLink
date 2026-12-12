using PayLink.Contracts;

namespace PayLink.Api.Modules.Catalog;

internal static class CatalogMapper
{
    public static BillerServiceInfo ToInfo(BillerService service) => new(
        service.Id,
        service.Name,
        service.BillerId,
        service.Biller.Code,
        service.Biller.Protocol,
        service.Biller.BaseUrl,
        service.Biller.TimeoutSeconds,
        service.Category,
        service.MinAmount,
        service.MaxAmount,
        service.SupportsInquiry,
        service.FeeRuleId,
        service.InputFields.Select(f => new InputFieldInfo(f.Name, f.Label, f.ValidationRegex, f.Required)).ToList());

    public static ServiceDto ToDto(BillerService service) => new(
        service.Id,
        service.BillerId,
        service.Name,
        service.Category,
        service.MinAmount,
        service.MaxAmount,
        service.SupportsInquiry,
        service.FeeRuleId,
        service.Active,
        service.InputFields.Select(f => new InputFieldDto(f.Name, f.Label, f.ValidationRegex, f.Required)).ToList());

    public static BillerDto ToDto(Biller biller) => new(
        biller.Id,
        biller.Code,
        biller.Name,
        biller.Protocol,
        biller.BaseUrl,
        biller.TimeoutSeconds,
        biller.Active,
        biller.Services.OrderBy(s => s.Name).Select(ToDto).ToList());
}
