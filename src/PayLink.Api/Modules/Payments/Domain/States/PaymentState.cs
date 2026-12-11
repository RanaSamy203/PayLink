namespace PayLink.Api.Modules.Payments.Domain.States;

/// <summary>Base for all payment states. A state only answers "which next states are legal?".</summary>
public abstract class PaymentState : IPaymentState
{
    private readonly HashSet<PaymentStatus> _allowedNext;

    protected PaymentState(PaymentStatus status, params PaymentStatus[] allowedNext)
    {
        Status = status;
        _allowedNext = [.. allowedNext];
    }

    public PaymentStatus Status { get; }

    public IReadOnlyCollection<PaymentStatus> AllowedNext => _allowedNext;

    public bool CanTransitionTo(PaymentStatus next) => _allowedNext.Contains(next);
}