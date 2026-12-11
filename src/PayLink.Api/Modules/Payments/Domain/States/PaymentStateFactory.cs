namespace PayLink.Api.Modules.Payments.Domain.States;

/// <summary>Maps the persisted <see cref="PaymentStatus"/> to its (shared) state object.</summary>
public static class PaymentStateFactory
{
    private static readonly Dictionary<PaymentStatus, IPaymentState> States = new IPaymentState[]
    {
        new InitiatedState(), new FundsHeldState(), new SentToBillerState(),
        new CompletedState(), new FailedState(), new UnknownState(),
        new RejectedState(), new RefundedState()
    }.ToDictionary(s => s.Status);

    public static IPaymentState For(PaymentStatus status) =>
        States.TryGetValue(status, out var state)
            ? state
            : throw new ArgumentOutOfRangeException(nameof(status), status, null);
}