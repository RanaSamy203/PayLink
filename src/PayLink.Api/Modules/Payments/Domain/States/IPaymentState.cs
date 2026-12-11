namespace PayLink.Api.Modules.Payments.Domain.States;

/// <summary>Behaviour of one payment status. Implementations are stateless and shared.</summary>
public interface IPaymentState
{
    PaymentStatus Status { get; }
    IReadOnlyCollection<PaymentStatus> AllowedNext { get; }
    bool CanTransitionTo(PaymentStatus next);
}