using PayLink.Api.Modules.Payments.Domain.States;

namespace PayLink.Api.Modules.Payments.Domain;

/// <summary>
/// Payment aggregate. Status changes only through <see cref="TransitionTo"/>,
/// which enforces the lifecycle and records every change in <see cref="StatusChanges"/>.
/// </summary>
public sealed class Payment
{
    private const string CreatedEvent = "PAYMENT_CREATED";

    private readonly List<PaymentStatusChange> _statusChanges = [];

    private Payment() { } // EF Core

    public Guid Id { get; private set; }
    public string Reference { get; private set; } = null!;
    public Guid CustomerId { get; private set; }
    public Guid? AgentId { get; private set; }
    public Guid ServiceId { get; private set; }
    public Guid? InquiryId { get; private set; }
    public string IdempotencyKey { get; private set; } = null!;
    public string RequestHash { get; private set; } = null!;
    public string BillAccountRef { get; private set; } = null!;

    public decimal Amount { get; private set; }
    public decimal Fee { get; private set; }
    public decimal Total { get; private set; }

    public PaymentStatus Status { get; private set; }
    public string? BillerReference { get; set; }
    public string? FailureReason { get; set; }
    public int RetryCount { get; private set; }
    public DateTimeOffset? NextRetryAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public IReadOnlyCollection<PaymentStatusChange> StatusChanges => _statusChanges;

    public void RecordBillerReference(string? billerReference) => BillerReference = billerReference;
    public void RecordFailureReason(string? reason) => FailureReason = reason;
    public void ScheduleRetry(DateTimeOffset? nextRetryAt) => NextRetryAt = nextRetryAt;
    public void RegisterRetryAttempt() => RetryCount++;
    public void ResetRetries()
    {
        RetryCount = 0;
        NextRetryAt = null;
    }

    // Derived from Status, never persisted (EF ignores non-public properties).
    private IPaymentState State => PaymentStateFactory.For(Status);

    /// <summary>Creates a payment in <see cref="PaymentStatus.Initiated"/> with its first history row.</summary>
    public static Payment Create(
        string reference, Guid customerId, Guid serviceId, string idempotencyKey,
        string requestHash, string billAccountRef, decimal amount, decimal fee,
        decimal total, DateTimeOffset createdAt, Guid? agentId = null, Guid? inquiryId = null)
    {
        var payment = new Payment
        {
            Id = Guid.NewGuid(),
            Reference = reference,
            CustomerId = customerId,
            AgentId = agentId,
            ServiceId = serviceId,
            InquiryId = inquiryId,
            IdempotencyKey = idempotencyKey,
            RequestHash = requestHash,
            BillAccountRef = billAccountRef,
            Amount = amount,
            Fee = fee,
            Total = total,
            Status = PaymentStatus.Initiated,
            CreatedAt = createdAt,
            UpdatedAt = createdAt
        };

        payment.AddHistory(null, PaymentStatus.Initiated, CreatedEvent, null, createdAt);
        return payment;
    }

    /// <summary>
    /// Moves to <paramref name="next"/> if the lifecycle allows it.
    /// </summary>
    /// <exception cref="InvalidPaymentTransitionException">
    /// The transition is not allowed. The payment is left completely unchanged.
    /// </exception>
    public void TransitionTo(PaymentStatus next, string eventName, string? reason = null)
    {
        if (!State.CanTransitionTo(next))
            throw new InvalidPaymentTransitionException(Status, next);

        var now = DateTimeOffset.UtcNow;
        var from = Status;

        Status = next;
        UpdatedAt = now;
        AddHistory(from, next, eventName, reason, now);
    }

    private void AddHistory(
        PaymentStatus? from, PaymentStatus to, string eventName, string? reason, DateTimeOffset at)
        => _statusChanges.Add(new PaymentStatusChange(Id, from, to, eventName, reason, at));
}