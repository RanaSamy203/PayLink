using PayLink.Api.Modules.Catalog;
using PayLink.Contracts;

namespace PayLink.Tests.Catalog;

public class CatalogValidatorTests
{
    private static ServiceRequest ValidService() => new(
        "Electricity bill",
        ServiceCategory.Electricity,
        5.00m,
        10000.00m,
        true,
        null,
        [new InputFieldRequest("meter_number", "Meter number", "^[0-9]{6,12}$")]);

    [Fact]
    public void ValidBiller_HasNoErrors()
    {
        var request = new BillerRequest("ELECTROCO", "ElectroCo", BillerProtocol.RestJson, "http://electroco-mock:8080", 10);

        Assert.Empty(CatalogValidator.ValidateBiller(request));
    }

    [Theory]
    [InlineData("", "ElectroCo", "http://x:8080", 10)]
    [InlineData("electro co", "ElectroCo", "http://x:8080", 10)]
    [InlineData("ELECTROCO", "", "http://x:8080", 10)]
    [InlineData("ELECTROCO", "ElectroCo", "not a url", 10)]
    [InlineData("ELECTROCO", "ElectroCo", "ftp://x", 10)]
    [InlineData("ELECTROCO", "ElectroCo", "http://x:8080", 0)]
    [InlineData("ELECTROCO", "ElectroCo", "http://x:8080", 121)]
    public void InvalidBiller_IsRejected(string code, string name, string url, int timeout)
    {
        var request = new BillerRequest(code, name, BillerProtocol.RestJson, url, timeout);

        Assert.NotEmpty(CatalogValidator.ValidateBiller(request));
    }

    [Fact]
    public void ValidService_HasNoErrors()
    {
        Assert.Empty(CatalogValidator.ValidateService(ValidService(), BillerProtocol.RestJson));
    }

    [Fact]
    public void Service_MaxBelowMin_IsRejected()
    {
        var request = ValidService() with { MinAmount = 100m, MaxAmount = 50m };

        Assert.NotEmpty(CatalogValidator.ValidateService(request, BillerProtocol.RestJson));
    }

    [Fact]
    public void Service_WithMoreThanTwoDecimals_IsRejected()
    {
        var request = ValidService() with { MinAmount = 5.005m };

        Assert.NotEmpty(CatalogValidator.ValidateService(request, BillerProtocol.RestJson));
    }

    [Fact]
    public void Service_WithoutInputFields_IsRejected()
    {
        var request = ValidService() with { InputFields = [] };

        Assert.NotEmpty(CatalogValidator.ValidateService(request, BillerProtocol.RestJson));
    }

    [Fact]
    public void Service_WithDuplicateFieldNames_IsRejected()
    {
        var request = ValidService() with
        {
            InputFields = [new InputFieldRequest("meter_number", "Meter"), new InputFieldRequest("METER_NUMBER", "Meter again")],
        };

        Assert.NotEmpty(CatalogValidator.ValidateService(request, BillerProtocol.RestJson));
    }

    [Fact]
    public void Service_WithBrokenRegex_IsRejected()
    {
        var request = ValidService() with { InputFields = [new InputFieldRequest("meter_number", "Meter", "([")] };

        Assert.NotEmpty(CatalogValidator.ValidateService(request, BillerProtocol.RestJson));
    }

    [Fact]
    public void BatchBiller_CannotSupportLiveInquiry()
    {
        var request = ValidService() with { SupportsInquiry = true };

        Assert.NotEmpty(CatalogValidator.ValidateService(request, BillerProtocol.BatchCsv));
        Assert.Empty(CatalogValidator.ValidateService(request with { SupportsInquiry = false }, BillerProtocol.BatchCsv));
    }
}
