using PayLink.Contracts;

namespace PayLink.Api.Modules.Catalog;

// ---- Requests (admin) ----
public sealed record BillerRequest(
    string Code,
    string Name,
    BillerProtocol Protocol,
    string BaseUrl,
    int TimeoutSeconds = 10,
    string? Reason = null);

public sealed record BillerUpdateRequest(
    string Name,
    BillerProtocol Protocol,
    string BaseUrl,
    int TimeoutSeconds,
    string? Reason = null);

public sealed record InputFieldRequest(
    string Name,
    string Label,
    string? ValidationRegex = null,
    bool Required = true);

public sealed record ServiceRequest(
    string Name,
    ServiceCategory Category,
    decimal MinAmount,
    decimal MaxAmount,
    bool SupportsInquiry,
    Guid? FeeRuleId,
    IReadOnlyList<InputFieldRequest> InputFields,
    string? Reason = null);

public sealed record StatusRequest(bool Active, string Reason);

// ---- Responses (admin) ----
public sealed record InputFieldDto(string Name, string Label, string? ValidationRegex, bool Required);

public sealed record ServiceDto(
    Guid Id,
    Guid BillerId,
    string Name,
    ServiceCategory Category,
    decimal MinAmount,
    decimal MaxAmount,
    bool SupportsInquiry,
    Guid? FeeRuleId,
    bool Active,
    IReadOnlyList<InputFieldDto> InputFields);

public sealed record BillerDto(
    Guid Id,
    string Code,
    string Name,
    BillerProtocol Protocol,
    string BaseUrl,
    int TimeoutSeconds,
    bool Active,
    IReadOnlyList<ServiceDto> Services);
