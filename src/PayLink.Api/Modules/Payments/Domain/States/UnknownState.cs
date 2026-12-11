namespace PayLink.Api.Modules.Payments.Domain.States;

public sealed class UnknownState()
    : PaymentState(PaymentStatus.Unknown, PaymentStatus.Completed, PaymentStatus.Failed);