using PayLink.Api.Modules.BillerIntegration.Contracts;

namespace PayLink.Api.Modules.BillerIntegration.Adapters.ElectroCo;

public class ElectroCoAdapter : IBillerAdapter
{
    private readonly HttpClient _httpClient;

    public ElectroCoAdapter(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public Task<BillerInquiryResult> InquireAsync(
        BillerInquiryRequest request,
        CancellationToken cancellationToken = default)
    {
        // TODO: Implement using the ElectroCo API specification.
        throw new NotImplementedException(
            "ElectroCo inquiry integration is not implemented yet.");
    }

    public Task<BillerPaymentResult> PayAsync(
        BillerPaymentRequest request,
        CancellationToken cancellationToken = default)
    {
        // TODO:
        // Implement ElectroCo REST/JSON integration.
        // The actual endpoint, JSON fields, and signing rules
        // must come from the ElectroCo API specification.

        throw new NotImplementedException(
            "ElectroCo integration is not implemented yet.");
    }
}
