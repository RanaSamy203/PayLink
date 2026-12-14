using PayLink.Api.Modules.BillerIntegration.Contracts;

namespace PayLink.Api.Modules.BillerIntegration.Adapters.TopUpNet;

public class TopUpNetAdapter : IBillerAdapter
{
    private readonly HttpClient _httpClient;

    public TopUpNetAdapter(HttpClient httpClient)
    {
        _httpClient = httpClient;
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