namespace PayLink.Api.Modules.BillerIntegration.Contracts
{
    public interface IBillerAdapter
    {
        Task<BillerInquiryResult> InquireAsync(
            BillerInquiryRequest request,
            CancellationToken cancellationToken = default);

        Task<BillerPaymentResult> PayAsync(
            BillerPaymentRequest request,
            CancellationToken cancellationToken = default);
    }
}
