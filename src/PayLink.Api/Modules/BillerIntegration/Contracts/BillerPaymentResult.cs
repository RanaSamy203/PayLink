namespace PayLink.Api.Modules.BillerIntegration.Contracts;

public class BillerPaymentResult
{
    public bool IsSuccess { get; set; }

    public bool IsPending { get; set; }

    public string? BillerReference { get; set; }

    public string? FailureReason { get; set; }
}