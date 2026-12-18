namespace PayLink.Api.Modules.Payments.Domain;

public sealed class AccountBlock
{
    public Guid Id { get; set; }
    public Guid CustomerId { get; set; }
    public DateTimeOffset? BlockedUntil { get; set; }
    public string Reason { get; set; } = "";
    public string Kind { get; set; } = "MANUAL";
    public Guid? CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class PaymentAuditLog
{
    public Guid Id { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public Guid? ActorId { get; set; }
    public string Action { get; set; } = "";
    public string EntityType { get; set; } = "";
    public Guid EntityId { get; set; }
    public string Details { get; set; } = "";
    public string Reason { get; set; } = "";
}

public sealed class RefundRequest
{
    public Guid Id { get; set; }
    public Guid PaymentId { get; set; }
    public Guid RequestedBy { get; set; }
    public string Reason { get; set; } = "";
    public string Status { get; set; } = "PENDING";
    public Guid? DecidedBy { get; set; }
    public string? DecisionReason { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
}
