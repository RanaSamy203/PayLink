namespace PayLink.Api.Modules.BillerIntegration.Contracts;

public sealed class BillerInquiryResult
{
    public bool IsSuccess { get; set; }
    public string? InquiryReference { get; set; }
    public decimal Amount { get; set; }
    public string? FailureReason { get; set; }
    public string? Operator { get; set; }
    public decimal[]? AllowedAmounts { get; set; }
}
