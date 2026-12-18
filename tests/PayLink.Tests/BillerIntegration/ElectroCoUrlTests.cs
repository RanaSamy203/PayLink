using Microsoft.Extensions.Configuration;
using PayLink.Api.Modules.BillerIntegration;

namespace PayLink.Tests.BillerIntegration;

public sealed class ElectroCoUrlTests
{
    [Fact]
    public void Docker_resolves_electroco_service_name_and_internal_port()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Billers:ElectroCo:BaseUrl"] = "http://electroco-mock:8080"
            })
            .Build();

        var url = BillerAdapterFactory.ResolveElectroCoBaseUrl(
            "http://electroco-mock:8080",
            configuration,
            runningInContainer: true);

        Assert.Equal("http://electroco-mock:8080", url);
    }

    [Fact]
    public void Local_development_resolves_published_mock_port()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Billers:ElectroCo:LocalBaseUrl"] = "http://localhost:8083"
            })
            .Build();

        var url = BillerAdapterFactory.ResolveElectroCoBaseUrl(
            "http://electroco-mock:8080",
            configuration,
            runningInContainer: false);

        Assert.Equal("http://localhost:8083", url);
    }

    [Fact]
    public void Resolution_never_returns_removed_local_mock_port()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Billers:ElectroCo:BaseUrl"] = "http://electroco-mock:8080",
                ["Billers:ElectroCo:LocalBaseUrl"] = "http://localhost:8083"
            })
            .Build();

        var dockerUrl = BillerAdapterFactory.ResolveElectroCoBaseUrl(
            "http://electroco-mock:8080", configuration, true);
        var localUrl = BillerAdapterFactory.ResolveElectroCoBaseUrl(
            "http://electroco-mock:8080", configuration, false);

        Assert.DoesNotContain("8091", dockerUrl);
        Assert.DoesNotContain("8091", localUrl);
    }
}
