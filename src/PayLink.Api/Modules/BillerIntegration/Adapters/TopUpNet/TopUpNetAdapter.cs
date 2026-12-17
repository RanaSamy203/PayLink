using PayLink.Api.Modules.BillerIntegration.Contracts;

namespace PayLink.Api.Modules.BillerIntegration.Adapters.TopUpNet;

public class TopUpNetAdapter : IBillerAdapter
{
    private readonly HttpClient _httpClient;

    public TopUpNetAdapter(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public Task<BillerInquiryResult> InquireAsync(
        BillerInquiryRequest request,
        CancellationToken cancellationToken = default)
    {
        // TODO: Implement using the TopUpNet API specification.
        throw new NotImplementedException(
            "TopUpNet inquiry integration is not implemented yet.");
    }

    public Task<BillerPaymentResult> PayAsync(
        BillerPaymentRequest request,
        CancellationToken cancellationToken = default)
    {
        // TODO:
        // Implement TopUpNet REST integration.
        // Its asynchronous callback handling will be added
        // separately using the documented callback contract.

        throw new NotImplementedException(
            "TopUpNet integration is not implemented yet.");
    }
}