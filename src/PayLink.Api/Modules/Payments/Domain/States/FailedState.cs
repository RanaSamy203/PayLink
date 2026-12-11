namespace PayLink.Api.Modules.Payments.Domain.States;

public sealed class FailedState() : PaymentState(PaymentStatus.Failed, PaymentStatus.Refunded);