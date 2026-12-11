namespace PayLink.Api.Modules.Payments.Domain.States;

public sealed class SentToBillerState()
    : PaymentState(PaymentStatus.SentToBiller,
        PaymentStatus.Completed, PaymentStatus.Failed, PaymentStatus.Unknown);