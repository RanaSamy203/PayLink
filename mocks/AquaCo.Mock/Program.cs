using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

var keyId = app.Configuration["Signing:KeyId"] ?? "paylink-dev";
var secret = app.Configuration["Signing:Secret"]
    ?? throw new InvalidOperationException("Signing:Secret is missing.");
var payments = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
var bills = new Dictionary<string, (string Name, long Piasters)>(StringComparer.OrdinalIgnoreCase)
{
    ["200001"] = ("Mona Farouk", 8250),
    ["200002"] = ("Khaled Nabil", 21900),
    ["288888"] = ("Slow Water Customer", 10000),
    ["299999"] = ("Decline Water Customer", 10000)
};

app.MapGet("/health", () => Results.Ok(new { service = "AquaCo.Mock", status = "Healthy" }));

app.MapPost("/api/v2/inquiries", async (HttpRequest request) =>
{
    if (!await HasValidSignature(request, keyId, secret))
        return Error("AQ-401", "Invalid request signature.", 401);
    var xml = XDocument.Parse(await ReadBodyAsync(request));
    var accountRef = xml.Root?.Element("AccountRef")?.Value;
    if (string.IsNullOrWhiteSpace(accountRef))
        return Error("AQ-400", "AccountRef is required.", 400);
    if (!bills.TryGetValue(accountRef, out var bill))
        return Error("AQ-404", "Account was not found.", 404);
    var response = new XDocument(new XElement("InquiryResponse",
        new XElement("InquiryRef", "AQ-I-" + Guid.NewGuid().ToString("N")[..12]),
        new XElement("AccountRef", accountRef),
        new XElement("CustomerLabel", bill.Name),
        new XElement("OutstandingPiasters", bill.Piasters),
        new XElement("BillingPeriod", "2026-11"),
        new XElement("Status", "Outstanding")));
    return Results.Content(response.ToString(SaveOptions.DisableFormatting), "application/xml");
});

app.MapPost("/api/v2/payments", async (HttpRequest request) =>
{
    if (!await HasValidSignature(request, keyId, secret))
        return Error("AQ-401", "Invalid request signature.", 401);
    var xml = XDocument.Parse(await ReadBodyAsync(request));
    var paymentRef = xml.Root?.Element("PaymentRef")?.Value ?? "";
    var accountRef = xml.Root?.Element("AccountRef")?.Value ?? "";
    var amount = long.TryParse(xml.Root?.Element("AmountPiasters")?.Value, out var parsed) ? parsed : 0;

    if (payments.TryGetValue(paymentRef, out var stored))
        return Results.Content(stored, "application/xml");
    if (!bills.TryGetValue(accountRef, out var bill))
        return Error("AQ-404", "Account was not found.", 404);
    if (amount <= 0)
        return Error("AQ-400", "Invalid payment request.", 400);
    if (amount > bill.Piasters)
        return Error("AQ-422", "Amount exceeds outstanding bill.", 422);

    var delay = accountRef == "288888" ? 12
        : int.TryParse(request.Headers["X-Simulate-Delay-Seconds"], out var headerDelay) ? headerDelay : 0;
    if (delay == 0)
    {
        var random = Random.Shared.Next(2000, 4001);
        await Task.Delay(random);
    }
    else
    {
        await Task.Delay(TimeSpan.FromSeconds(delay));
    }

    var failure = accountRef == "299999" || request.Headers["X-Simulate-Failure"] == "true";
    var response = new XDocument(new XElement("PaymentResponse",
        new XElement("PaymentRef", paymentRef),
        new XElement("Status", failure ? "Failed" : "Paid"),
        new XElement("ProviderReference", failure ? "AQ-DECLINED" : "AQ-" + Guid.NewGuid().ToString("N")[..12]),
        new XElement("Message", failure ? "Payment was declined by the mock biller." : "Payment confirmed.")));
    var xmlText = response.ToString(SaveOptions.DisableFormatting);
    return Results.Content(payments.GetOrAdd(paymentRef, xmlText), "application/xml");
});

app.Run();

static async Task<string> ReadBodyAsync(HttpRequest request)
{
    request.EnableBuffering();
    request.Body.Position = 0;
    using var reader = new StreamReader(request.Body, Encoding.UTF8, leaveOpen: true);
    var body = await reader.ReadToEndAsync();
    request.Body.Position = 0;
    return body;
}

static async Task<bool> HasValidSignature(HttpRequest request, string keyId, string secret)
{
    if (!string.Equals(request.Headers["X-AquaCo-KeyId"].ToString(), keyId, StringComparison.Ordinal))
        return false;
    var supplied = request.Headers["X-AquaCo-Signature"].ToString();
    if (string.IsNullOrWhiteSpace(supplied))
        return false;
    var body = await ReadBodyAsync(request);
    var expected = Convert.ToHexString(HMACSHA256.HashData(
        Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body))).ToLowerInvariant();
    var suppliedBytes = Encoding.UTF8.GetBytes(supplied.ToLowerInvariant());
    var expectedBytes = Encoding.UTF8.GetBytes(expected);
    return suppliedBytes.Length == expectedBytes.Length &&
        CryptographicOperations.FixedTimeEquals(suppliedBytes, expectedBytes);
}

static IResult Error(string code, string message, int statusCode)
{
    var xml = new XDocument(new XElement("Error",
        new XElement("Code", code),
        new XElement("Message", message)));
    return Results.Content(xml.ToString(SaveOptions.DisableFormatting), "application/xml", statusCode: statusCode);
}
