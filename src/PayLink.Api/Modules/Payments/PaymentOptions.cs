namespace PayLink.Api.Modules.Payments;

public sealed class PaymentOptions
{
    public string CallbackBaseUrl { get; set; } = "http://paylink-api:8080";
    public int[] RetryDelaysMinutes { get; set; } = [1, 5, 15];
    public int PendingCheckMinutes { get; set; } = 1;
    public int RetryPollSeconds { get; set; } = 15;
    public int VelocityMaxPayments { get; set; } = 5;
    public int VelocityWindowSeconds { get; set; } = 60;
    public int VelocityBlockMinutes { get; set; } = 10;
}
