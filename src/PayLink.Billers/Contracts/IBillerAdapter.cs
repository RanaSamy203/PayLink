namespace PayLink.Billers.Contracts;

/// <summary>One adapter per biller. Hides protocol, field names, units and error codes.</summary>
public interface IBillerAdapter
{
    string BillerCode { get; }

    /// <summary>False for billers with no live inquiry (TopUpNet, NetCo): the caller uses the amount the customer typed.</summary>
    bool SupportsLiveInquiry { get; }

    Task<BillInquiryResult> InquireAsync(BillInquiryRequest request, CancellationToken ct = default);

    /// <summary>Never throws for biller problems: timeouts and network errors come back as Status = Unknown.</summary>
    Task<BillerPaymentResult> PayAsync(BillerPaymentRequest request, CancellationToken ct = default);

    /// <summary>Used by the retry rule (after 1, 5 and 15 minutes) for payments in Unknown.</summary>
    Task<BillerPaymentResult> QueryStatusAsync(string paymentReference, CancellationToken ct = default);
}

public interface IBillerAdapterFactory
{
    IReadOnlyCollection<string> SupportedCodes { get; }

    /// <exception cref="BillerNotSupportedException">No adapter registered for this code.</exception>
    IBillerAdapter Create(string billerCode);
}

/// <summary>Implemented by Part A (Payment Core). Called when an async biller (callback / result file) answers.</summary>
public interface IBillerOutcomeSink
{
    Task OnBillerOutcomeAsync(string paymentReference, BillerPaymentStatus status,
        string? errorCode, string? message, CancellationToken ct = default);
}

public sealed class BillerNotSupportedException : Exception
{
    public BillerNotSupportedException(string code) : base($"No biller adapter registered for '{code}'.") { }
}
