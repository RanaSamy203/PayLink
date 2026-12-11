namespace PayLink.Api.Modules.Payments.Domain;

public sealed class PaymentStatusChange
{
    private PaymentStatusChange() { } // EF Core

    internal PaymentStatusChange(
        Guid paymentId, PaymentStatus? from, PaymentStatus to,
        string eventName, string? reason, DateTimeOffset changedAt)
    {
        Id = Guid.NewGuid();
        PaymentId = paymentId;
        FromStatus = from;
        ToStatus = to;
        Event = eventName;
        Reason = reason;
        ChangedAt = changedAt;
    }

    public Guid Id { get; private set; }
    public Guid PaymentId { get; private set; }
    public PaymentStatus? FromStatus { get; private set; }
    public PaymentStatus ToStatus { get; private set; }
    public string Event { get; private set; } = null!;
    public string? Reason { get; private set; }
    public DateTimeOffset ChangedAt { get; private set; }
}