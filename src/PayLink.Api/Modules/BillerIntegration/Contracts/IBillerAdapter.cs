namespace PayLink.Api.Modules.BillerIntegration.Contracts
{
    public interface IBillerAdapter
    {
        Task<BillerPaymentResult> PayAsync(
            BillerPaymentRequest request,
            CancellationToken cancellationToken = default);
    }
}
