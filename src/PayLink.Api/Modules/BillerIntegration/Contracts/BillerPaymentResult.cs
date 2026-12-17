namespace PayLink.Api.Modules.BillerIntegration.Contracts;

public sealed record BillerPaymentResult(
    BillerPaymentOutcome Outcome,
    string? BillerReference = null,
    string? FailureReason = null)
{
    public bool IsSuccess => Outcome == BillerPaymentOutcome.Success;
    public bool IsPending => Outcome == BillerPaymentOutcome.Pending;
    public bool IsTimedOut => Outcome == BillerPaymentOutcome.TimedOut;

    public static BillerPaymentResult Success(string billerReference) =>
        new(BillerPaymentOutcome.Success, billerReference);

    public static BillerPaymentResult Declined(string reason) =>
        new(BillerPaymentOutcome.Declined, FailureReason: reason);

    public static BillerPaymentResult Pending(string? billerReference = null) =>
        new(BillerPaymentOutcome.Pending, billerReference);

    public static BillerPaymentResult TimedOut() =>
        new(BillerPaymentOutcome.TimedOut, FailureReason: "The biller did not respond before timeout.");
}

public enum BillerPaymentOutcome
{
    Success,
    Declined,
    Pending,
    TimedOut
}