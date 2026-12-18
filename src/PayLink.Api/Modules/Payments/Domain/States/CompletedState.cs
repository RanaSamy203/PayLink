namespace PayLink.Api.Modules.Payments.Domain.States;

public sealed class CompletedState()
    : PaymentState(PaymentStatus.Completed, PaymentStatus.Refunded);