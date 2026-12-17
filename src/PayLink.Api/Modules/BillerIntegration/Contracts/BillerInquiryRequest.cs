namespace PayLink.Api.Modules.BillerIntegration.Contracts;

public sealed class BillerInquiryRequest
{
    public string BillAccountRef { get; set; } = string.Empty;
    public string BillerCode { get; set; } = string.Empty;
}
