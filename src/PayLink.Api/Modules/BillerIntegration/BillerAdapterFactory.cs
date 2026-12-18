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
    private readonly IConfiguration _configuration;
    private readonly bool _runningInContainer;

    public BillerAdapterFactory(
        ElectroCoAdapter electroCoAdapter,
        AquaCoAdapter aquaCoAdapter,
        TopUpNetAdapter topUpNetAdapter,
        IConfiguration configuration)
    {
        _electroCoAdapter = electroCoAdapter;
        _aquaCoAdapter = aquaCoAdapter;
        _topUpNetAdapter = topUpNetAdapter;
        _configuration = configuration;
        _runningInContainer =
            string.Equals(Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"), "true", StringComparison.OrdinalIgnoreCase)
            || File.Exists("/.dockerenv");
    }

    public IBillerAdapter GetAdapter(BillerServiceInfo service)
    {
        ArgumentNullException.ThrowIfNull(service);

        var billerCode = service.BillerCode.Trim().ToLowerInvariant();
        if (billerCode == "electroco")
        {
            var adapterBaseUrl = ResolveElectroCoBaseUrl(
                service.BaseUrl,
                _configuration,
                _runningInContainer);
            _electroCoAdapter.HttpClient.BaseAddress = new Uri(adapterBaseUrl.TrimEnd('/') + "/");
            _electroCoAdapter.HttpClient.Timeout = TimeSpan.FromSeconds(service.TimeoutSeconds);
            return _electroCoAdapter;
        }

        if (billerCode == "aquaco")
        {
            var adapterBaseUrl = _runningInContainer
                ? _configuration["Billers:AquaCo:BaseUrl"] ?? "http://aquaco-mock:8080"
                : _configuration["Billers:AquaCo:LocalBaseUrl"] ?? "http://localhost:8092";
            _aquaCoAdapter.HttpClient.BaseAddress = new Uri(adapterBaseUrl.TrimEnd('/') + "/");
            _aquaCoAdapter.HttpClient.Timeout = TimeSpan.FromSeconds(service.TimeoutSeconds);
            return _aquaCoAdapter;
        }

        if (billerCode == "topupnet")
        {
            var adapterBaseUrl = _runningInContainer
                ? _configuration["Billers:TopUpNet:BaseUrl"] ?? "http://topupnet-mock:8080"
                : _configuration["Billers:TopUpNet:LocalBaseUrl"] ?? "http://localhost:8093";
            _topUpNetAdapter.HttpClient.BaseAddress = new Uri(adapterBaseUrl.TrimEnd('/') + "/");
            _topUpNetAdapter.HttpClient.Timeout = TimeSpan.FromSeconds(service.TimeoutSeconds);
            return _topUpNetAdapter;
        }

        throw new NotSupportedException($"Biller '{service.BillerCode}' is not supported.");
    }

    public static string ResolveElectroCoBaseUrl(
        string billerBaseUrl,
        IConfiguration configuration,
        bool runningInContainer)
    {
        if (runningInContainer)
        {
            return configuration["Billers:ElectroCo:BaseUrl"]
                ?? (billerBaseUrl.Contains("electroco-mock", StringComparison.OrdinalIgnoreCase)
                    ? "http://electroco-mock:8080"
                    : billerBaseUrl);
        }

        return configuration["Billers:ElectroCo:LocalBaseUrl"]
            ?? "http://localhost:8083";
    }

    public static string ResolveAquaCoBaseUrl(
        string billerBaseUrl,
        IConfiguration configuration,
        bool runningInContainer)
    {
        return runningInContainer
            ? configuration["Billers:AquaCo:BaseUrl"] ?? "http://aquaco-mock:8080"
            : configuration["Billers:AquaCo:LocalBaseUrl"] ?? "http://localhost:8092";
    }

    public static string ResolveTopUpNetBaseUrl(
        string billerBaseUrl,
        IConfiguration configuration,
        bool runningInContainer)
    {
        return runningInContainer
            ? configuration["Billers:TopUpNet:BaseUrl"] ?? "http://topupnet-mock:8080"
            : configuration["Billers:TopUpNet:LocalBaseUrl"] ?? "http://localhost:8093";
    }

}