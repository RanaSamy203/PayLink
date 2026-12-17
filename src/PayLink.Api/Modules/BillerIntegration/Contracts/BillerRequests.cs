namespace PayLink.Api.Modules.BillerIntegration.Contracts;

public sealed record BillerInquiryRequest(string BillAccountRef, string BaseUrl, int Timeout);

public sealed record BillerInquiryResult(
    bool Found,
    decimal Amount,
    string? CustomerLabel,
    string? InquiryRef,
    string? Message,
    bool IsTimedOut = false);

public sealed record BillerPaymentRequest(
    string PaymentReference,
    string BillAccountRef,
    decimal Amount,
    string BaseUrl,
    int Timeout,
    string? CallbackUrl = null,
    string? InquiryRef = null);
