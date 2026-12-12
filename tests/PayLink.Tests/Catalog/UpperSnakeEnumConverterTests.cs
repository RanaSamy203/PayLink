using PayLink.Api.Shared;
using PayLink.Contracts;

namespace PayLink.Tests.Catalog;

public class UpperSnakeEnumConverterTests
{
    [Theory]
    [InlineData(BillerProtocol.RestJson, "REST_JSON")]
    [InlineData(BillerProtocol.SoapXml, "SOAP_XML")]
    [InlineData(BillerProtocol.AsyncRest, "ASYNC_REST")]
    [InlineData(BillerProtocol.BatchCsv, "BATCH_CSV")]
    public void ProtocolIsStoredAsInTheErDiagram(BillerProtocol protocol, string expected)
    {
        var converter = new UpperSnakeEnumConverter<BillerProtocol>();

        Assert.Equal(expected, converter.ConvertToProvider(protocol));
        Assert.Equal(protocol, converter.ConvertFromProvider(expected));
    }

    [Theory]
    [InlineData(ServiceCategory.Electricity, "ELECTRICITY")]
    [InlineData(ServiceCategory.Mobile, "MOBILE")]
    public void CategoryIsStoredInUpperCase(ServiceCategory category, string expected)
    {
        var converter = new UpperSnakeEnumConverter<ServiceCategory>();

        Assert.Equal(expected, converter.ConvertToProvider(category));
        Assert.Equal(category, converter.ConvertFromProvider(expected));
    }
}
