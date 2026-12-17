using PayLink.Api.Modules.BillerIntegration.Contracts;

namespace PayLink.Api.Modules.BillerIntegration.Adapters.AquaCo;

public class AquaCoAdapter : IBillerAdapter
{
    private readonly HttpClient _httpClient;

    public AquaCoAdapter(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public Task<BillerInquiryResult> InquireAsync(
        BillerInquiryRequest request,
        CancellationToken cancellationToken = default)
    {
        // TODO: Implement using the AquaCo API specification.
        throw new NotImplementedException(
            "AquaCo inquiry integration is not implemented yet.");
    }

    public Task<BillerPaymentResult> PayAsync(
        BillerPaymentRequest request,
        CancellationToken cancellationToken = default)
    {
        // TODO:
        // Implement AquaCo SOAP-style XML integration.
        // The XML request and response formats must come
        // from the AquaCo API specification.

        throw new NotImplementedException(
            "AquaCo integration is not implemented yet.");
    }
}
