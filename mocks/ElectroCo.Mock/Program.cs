using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase);
var app = builder.Build();

var signingKeyId = app.Configuration["Signing:KeyId"] ?? "paylink-dev";
var signingSecret = app.Configuration["Signing:Secret"]
    ?? throw new InvalidOperationException("Signing:Secret is missing.");

var inquiries = new Dictionary<string, (string Name, long Piasters)>(StringComparer.OrdinalIgnoreCase)
{
    ["123456"] = ("Sara Hassan", 35000),
    ["678901"] = ("Omar Ali", 12550),
    ["888888"] = ("Slow Customer", 10000),
    ["999999"] = ("Decline Customer", 10000)
};
var payments = new ConcurrentDictionary<string, object>(StringComparer.OrdinalIgnoreCase);

app.MapGet("/health", () => Results.Ok(new { service = "ElectroCo.Mock", status = "Healthy" }));

app.MapPost("/api/v1/inquiries", async (HttpContext http) =>
{
    var body = await http.Request.ReadFromJsonAsync<JsonElement>();
    var meterRef = body.GetProperty("meter_ref").GetString();
    if (meterRef is null || !inquiries.TryGetValue(meterRef, out var bill))
        return Results.NotFound(new { code = "EC-404", message = "Meter was not found." });
    return Results.Ok(new { meter_ref = meterRef, customer_name = bill.Name, amount_pounds = bill.Piasters / 100m, status = "Outstanding" });
});

app.MapPost("/api/v1/payments", async (HttpContext http) =>
{
    var body = await http.Request.ReadFromJsonAsync<JsonElement>();
    var paymentRef = body.GetProperty("payment_ref").GetString() ?? "";
    var meterRef = body.GetProperty("meter_ref").GetString() ?? "";
    var amount = body.GetProperty("amount_pounds").GetDecimal();
    if (payments.TryGetValue(paymentRef, out var previous))
        return Results.Ok(previous);
    if (!inquiries.TryGetValue(meterRef, out var bill))
        return Results.NotFound(new { code = "EC-404", message = "Meter was not found." });
    if (amount * 100m > bill.Piasters)
        return Results.Json(new { code = "EC-422", message = "Amount exceeds outstanding bill." }, statusCode: 422);
    var result = meterRef == "999999"
        ? new { paymentRef, status = "Failed", providerReference = "EC-DECLINED", message = "Payment was declined by the mock biller." }
        : new { paymentRef, status = "Paid", providerReference = "EC-" + Guid.NewGuid().ToString("N")[..12], message = "Payment confirmed." };
    return Results.Ok(payments.GetOrAdd(paymentRef, result));
});

app.MapPost("/api/v2/inquiries", async (HttpRequest request) =>
{
    if (!await HasValidSignature(request, signingKeyId, signingSecret))
        return Results.Json(new { code = "EC-401", message = "Invalid request signature." }, statusCode: 401);
    var input = await request.ReadFromJsonAsync<JsonElement>();
    var meterRef = input.TryGetProperty("meterRef", out var property) ? property.GetString() : null;
    if (meterRef is null || !inquiries.TryGetValue(meterRef, out var bill))
        return Results.NotFound(new { code = "EC-404", message = "Meter was not found." });
    return Results.Ok(new
    {
        inquiryRef = "EC-I-" + Guid.NewGuid().ToString("N")[..12],
        meterRef,
        customerLabel = bill.Name,
        outstandingPiasters = bill.Piasters,
        currency = "EGP",
        status = "Outstanding"
    });
});

app.MapPost("/api/v2/payments", async (HttpRequest request) =>
{
    if (!await HasValidSignature(request, signingKeyId, signingSecret))
        return Results.Json(new { code = "EC-401", message = "Invalid request signature." }, statusCode: 401);
    var input = await request.ReadFromJsonAsync<JsonElement>();
    var paymentRef = input.GetProperty("paymentRef").GetString() ?? "";
    var meterRef = input.GetProperty("meterRef").GetString() ?? "";
    var amountPiasters = input.GetProperty("amountPiasters").GetInt64();

    if (payments.TryGetValue(paymentRef, out var previous))
        return Results.Ok(previous);
    if (!inquiries.TryGetValue(meterRef, out var bill))
        return Results.NotFound(new { code = "EC-404", message = "Meter was not found." });
    if (amountPiasters <= 0)
        return Results.Json(new { code = "EC-400", message = "Invalid payment request." }, statusCode: 400);
    if (amountPiasters > bill.Piasters)
        return Results.Json(new { code = "EC-422", message = "Amount exceeds outstanding bill." }, statusCode: 422);

    var delay = meterRef == "888888" ? 12
        : int.TryParse(request.Headers["X-Simulate-Delay-Seconds"], out var requested) ? requested : 0;
    if (delay > 0)
        await Task.Delay(TimeSpan.FromSeconds(delay));

    var failure = meterRef == "999999" ||
        request.Headers["X-Simulate-Failure"] == "true";
    var result = failure
        ? new { paymentRef, status = "Failed", providerReference = "EC-DECLINED", message = "Payment was declined by the mock biller." }
        : new { paymentRef, status = "Paid", providerReference = "EC-" + Guid.NewGuid().ToString("N")[..12], message = "Payment confirmed." };
    return Results.Ok(payments.GetOrAdd(paymentRef, result));
});

app.Run();

static async Task<bool> HasValidSignature(HttpRequest request, string keyId, string secret)
{
    if (!string.Equals(request.Headers["X-ElectroCo-KeyId"].ToString(), keyId, StringComparison.Ordinal))
        return false;
    var supplied = request.Headers["X-ElectroCo-Signature"].ToString();
    if (string.IsNullOrWhiteSpace(supplied))
        return false;
    request.EnableBuffering();
    request.Body.Position = 0;
    using var reader = new StreamReader(request.Body, Encoding.UTF8, leaveOpen: true);
    var body = await reader.ReadToEndAsync();
    request.Body.Position = 0;
    var expected = Convert.ToHexString(HMACSHA256.HashData(
        Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body))).ToLowerInvariant();
    var suppliedBytes = Encoding.UTF8.GetBytes(supplied.ToLowerInvariant());
    var expectedBytes = Encoding.UTF8.GetBytes(expected);
    return suppliedBytes.Length == expectedBytes.Length &&
        CryptographicOperations.FixedTimeEquals(suppliedBytes, expectedBytes);
}
