namespace PayLink.Billers.Contracts;

public enum BillerPaymentStatus
{
    /// <summary>Biller confirmed the payment (Completed).</summary>
    Confirmed,
    /// <summary>Biller refused the payment (Failed).</summary>
    Refused,
    /// <summary>Biller accepted but will answer later (async: TopUpNet, NetCo). Payment stays SentToBiller.</summary>
    Accepted,
    /// <summary>Timeout / network error / bad response. Payment becomes Unknown. NEVER refund automatically.</summary>
    Unknown
}

/// <param name="AccountRef">Meter number, subscriber number or phone number.</param>
public sealed record BillInquiryRequest(string AccountRef);

public sealed record BillInquiryResult(
    bool Found, decimal Amount, string? CustomerName, string? BillReference, string? ErrorCode, string? Message)
{
    public static BillInquiryResult Ok(decimal amount, string? customerName, string? billReference) =>
        new(true, amount, customerName, billReference, null, null);

    public static BillInquiryResult Fail(string errorCode, string message) =>
        new(false, 0m, null, null, errorCode, message);
}

/// <param name="PaymentReference">Unique reference (idempotency key towards the biller). Amount is in EGP.</param>
public sealed record BillerPaymentRequest(string PaymentReference, string AccountRef, decimal Amount);

public sealed record BillerPaymentResult(
    BillerPaymentStatus Status, string? BillerReference, string? ErrorCode, string? Message)
{
    public static BillerPaymentResult Confirmed(string? billerReference) =>
        new(BillerPaymentStatus.Confirmed, billerReference, null, null);

    public static BillerPaymentResult Refused(string errorCode, string message) =>
        new(BillerPaymentStatus.Refused, null, errorCode, message);

    public static BillerPaymentResult Accepted(string? message = null) =>
        new(BillerPaymentStatus.Accepted, null, null, message);

    public static BillerPaymentResult Unknown(string message) =>
        new(BillerPaymentStatus.Unknown, null, "UNKNOWN", message);
}
