using PayLink.Contracts;

namespace PayLink.Api.Modules.Catalog;

public sealed class Biller
{
    public Guid Id { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public BillerProtocol Protocol { get; set; }

    public string BaseUrl { get; set; } = string.Empty;

    public int TimeoutSeconds { get; set; } = 10;

    public bool Active { get; set; } = true;

    public List<BillerService> Services { get; set; } = [];
}

public sealed class BillerService
{
    public Guid Id { get; set; }

    public Guid BillerId { get; set; }

    public Biller Biller { get; set; } = null!;

    /// <summary>Fee rule owned by the Fees module. No database foreign key yet: that table belongs to another module.</summary>
    public Guid? FeeRuleId { get; set; }

    public string Name { get; set; } = string.Empty;

    public ServiceCategory Category { get; set; }

    public decimal MinAmount { get; set; }

    public decimal MaxAmount { get; set; }

    public bool SupportsInquiry { get; set; }

    public bool Active { get; set; } = true;

    public List<ServiceInputField> InputFields { get; set; } = [];
}

public sealed class ServiceInputField
{
    public Guid Id { get; set; }

    public Guid ServiceId { get; set; }

    public BillerService Service { get; set; } = null!;

    public string Name { get; set; } = string.Empty;

    public string Label { get; set; } = string.Empty;

    public string? ValidationRegex { get; set; }

    public bool Required { get; set; } = true;
}
