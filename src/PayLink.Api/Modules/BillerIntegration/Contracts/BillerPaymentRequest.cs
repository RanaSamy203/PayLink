namespace PayLink.Api.Modules.BillerIntegration.Contracts;

public class BillerPaymentRequest
{
    public string PaymentReference { get; set; } = string.Empty;

    public string BillAccountRef { get; set; } = string.Empty;

    public decimal Amount { get; set; }

    public string? InquiryReference { get; set; }

    public bool SimulateFailure { get; set; }

    public bool SimulateAsync { get; set; }
}