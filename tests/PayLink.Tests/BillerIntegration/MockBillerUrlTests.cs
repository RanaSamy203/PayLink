using Microsoft.Extensions.Configuration;
using PayLink.Api.Modules.BillerIntegration;

namespace PayLink.Tests.BillerIntegration;

public sealed class MockBillerUrlTests
{
    private static IConfiguration Configuration() => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Billers:AquaCo:BaseUrl"] = "http://aquaco-mock:8080",
            ["Billers:AquaCo:LocalBaseUrl"] = "http://localhost:8092",
            ["Billers:TopUpNet:BaseUrl"] = "http://topupnet-mock:8080",
            ["Billers:TopUpNet:LocalBaseUrl"] = "http://localhost:8093"
        })
        .Build();

    [Fact]
    public void AquaCo_resolves_by_environment()
    {
        var configuration = Configuration();
        Assert.Equal("http://aquaco-mock:8080",
            BillerAdapterFactory.ResolveAquaCoBaseUrl("http://aquaco-mock:8080", configuration, true));
        Assert.Equal("http://localhost:8092",
            BillerAdapterFactory.ResolveAquaCoBaseUrl("http://aquaco-mock:8080", configuration, false));
    }

    [Fact]
    public void TopUpNet_resolves_by_environment()
    {
        var configuration = Configuration();
        Assert.Equal("http://topupnet-mock:8080",
            BillerAdapterFactory.ResolveTopUpNetBaseUrl("http://topupnet-mock:8080", configuration, true));
        Assert.Equal("http://localhost:8093",
            BillerAdapterFactory.ResolveTopUpNetBaseUrl("http://topupnet-mock:8080", configuration, false));
    }
}
