namespace PayLink.Api.Modules.BillerIntegration.Contracts;

public interface IBillerAdapter
{
    string BillerCode { get; }
    Task<BillerInquiryResult> InquireAsync(BillerInquiryRequest request, CancellationToken cancellationToken = default);
    Task<BillerPaymentResult> PayAsync(BillerPaymentRequest request, CancellationToken cancellationToken = default);
}
