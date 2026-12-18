namespace PayLink.Billers;

public sealed class BillersOptions
{
    /// <summary>Business rule: 10 seconds for live billers.</summary>
    public double TimeoutSeconds { get; set; } = 10;
    public ElectroCoOptions ElectroCo { get; set; } = new();
    public AquaCoOptions AquaCo { get; set; } = new();
    public TopUpNetOptions TopUpNet { get; set; } = new();
}

public sealed class ElectroCoOptions
{
    public string BaseUrl { get; set; } = "http://electroco-mock:8080/";
    /// <summary>1 = old API, 2 = new API (piasters + signed requests).</summary>
    public int ApiVersion { get; set; } = 2;
    public string KeyId { get; set; } = "";
    public string SigningKey { get; set; } = "";
    public string Secret { get => SigningKey; set => SigningKey = value; }
}

public sealed class AquaCoOptions
{
    public string BaseUrl { get; set; } = "http://aquaco-mock:8080/";
    public string KeyId { get; set; } = "";
    public string SigningKey { get; set; } = "";
    public string Secret { get => SigningKey; set => SigningKey = value; }
}

public sealed class TopUpNetOptions
{
    public string BaseUrl { get; set; } = "http://topupnet-mock:8080/";
    /// <summary>Public URL of PayLink's callback endpoint, sent to TopUpNet with each top-up.</summary>
    public string PublicCallbackUrl { get; set; } = "http://paylink:8080/api/callbacks/topupnet";
    public string CallbackSecret { get; set; } = "";
    public string KeyId { get; set; } = "";
    public string SigningKey { get; set; } = "";
    public string Secret { get => SigningKey; set => SigningKey = value; }
}
