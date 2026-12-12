namespace PayLink.Contracts;

/// <summary>
/// Public interface of the Biller Catalog module (owner: Member 3).
/// The Payment Processing and Biller Integration modules use it to find out how to reach a biller.
/// A service that is missing, disabled, or belongs to a disabled biller is "not available" and is never returned.
/// </summary>
public interface IBillerCatalog
{
    Task<IReadOnlyList<BillerServiceInfo>> GetActiveServicesAsync(CancellationToken ct = default);

    /// <summary>Returns null when the service does not exist or is not available.</summary>
    Task<BillerServiceInfo?> GetServiceAsync(Guid serviceId, CancellationToken ct = default);
}

public sealed record InputFieldInfo(string Name, string Label, string? ValidationRegex, bool Required);

public sealed record BillerServiceInfo(
    Guid ServiceId,
    string ServiceName,
    Guid BillerId,
    string BillerCode,
    BillerProtocol Protocol,
    string BaseUrl,
    int TimeoutSeconds,
    ServiceCategory Category,
    decimal MinAmount,
    decimal MaxAmount,
    bool SupportsInquiry,
    Guid? FeeRuleId,
    IReadOnlyList<InputFieldInfo> RequiredFields);
