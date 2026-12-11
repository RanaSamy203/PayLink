namespace PayLink.Api.Modules.Payments.Domain;

public sealed class InvalidPaymentTransitionException : InvalidOperationException
{
    public InvalidPaymentTransitionException(PaymentStatus current, PaymentStatus requested)
        : base($"Payment cannot move from {current} to {requested}.")
    {
        CurrentStatus = current;
        RequestedStatus = requested;
    }

    public PaymentStatus CurrentStatus { get; }
    public PaymentStatus RequestedStatus { get; }
}
