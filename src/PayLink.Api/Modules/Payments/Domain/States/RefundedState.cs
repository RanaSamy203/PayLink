namespace PayLink.Api.Modules.Payments.Domain.States;

public sealed class RefundedState() : PaymentState(PaymentStatus.Refunded);