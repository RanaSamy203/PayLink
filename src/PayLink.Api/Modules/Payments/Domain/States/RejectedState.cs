namespace PayLink.Api.Modules.Payments.Domain.States;

public sealed class RejectedState() : PaymentState(PaymentStatus.Rejected);