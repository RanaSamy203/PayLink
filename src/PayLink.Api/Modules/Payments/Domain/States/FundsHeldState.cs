namespace PayLink.Api.Modules.Payments.Domain.States;

public sealed class FundsHeldState()
    : PaymentState(PaymentStatus.FundsHeld, PaymentStatus.SentToBiller);