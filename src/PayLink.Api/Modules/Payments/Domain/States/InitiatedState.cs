namespace PayLink.Api.Modules.Payments.Domain.States;

public sealed class InitiatedState()
    : PaymentState(PaymentStatus.Initiated, PaymentStatus.FundsHeld, PaymentStatus.Rejected);