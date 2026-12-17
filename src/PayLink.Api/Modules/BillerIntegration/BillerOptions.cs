namespace PayLink.Api.Modules.BillerIntegration;

public sealed class BillerOptions
{
    public BillerCredentials ElectroCo { get; set; } = new();
    public BillerCredentials AquaCo { get; set; } = new();
    public BillerCredentials TopUpNet { get; set; } = new();
}

public sealed class BillerCredentials
{
    public string KeyId { get; set; } = "paylink-dev";
    public string Secret { get; set; } = "";
}
