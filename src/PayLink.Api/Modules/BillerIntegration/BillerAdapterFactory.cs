using PayLink.Contracts;
using PayLink.Api.Modules.BillerIntegration.Contracts;
using PayLink.Api.Modules.BillerIntegration.Adapters.ElectroCo;
using PayLink.Api.Modules.BillerIntegration.Adapters.AquaCo;
using PayLink.Api.Modules.BillerIntegration.Adapters.TopUpNet;

namespace PayLink.Api.Modules.BillerIntegration;

public class BillerAdapterFactory
{
    private readonly ElectroCoAdapter _electroCoAdapter;
    private readonly AquaCoAdapter _aquaCoAdapter;
    private readonly TopUpNetAdapter _topUpNetAdapter;

    public BillerAdapterFactory(
        ElectroCoAdapter electroCoAdapter,
        AquaCoAdapter aquaCoAdapter,
        TopUpNetAdapter topUpNetAdapter)
    {
        _electroCoAdapter = electroCoAdapter;
        _aquaCoAdapter = aquaCoAdapter;
        _topUpNetAdapter = topUpNetAdapter;
    }

    public IBillerAdapter GetAdapter(BillerServiceInfo service)
    {
        ArgumentNullException.ThrowIfNull(service);

        if (Uri.TryCreate(service.BaseUrl, UriKind.Absolute, out var baseUri))
        {
            var runningInContainer = File.Exists("/.dockerenv");
            var adapterBaseUrl = !runningInContainer &&
                baseUri.Host.Equals("electroco-mock", StringComparison.OrdinalIgnoreCase)
                    ? "http://localhost:8091"
                    : service.BaseUrl;
            _electroCoAdapter.HttpClient.BaseAddress = new Uri(adapterBaseUrl.TrimEnd('/') + "/");
            _electroCoAdapter.HttpClient.Timeout = TimeSpan.FromSeconds(service.TimeoutSeconds);
        }

        return service.BillerCode.Trim().ToLowerInvariant() switch
        {
            "electroco" => _electroCoAdapter,
            "aquaco" => _aquaCoAdapter,
            "topupnet" => _topUpNetAdapter,

            _ => throw new NotSupportedException(
                $"Biller '{service.BillerCode}' is not supported.")
        };
    }
}