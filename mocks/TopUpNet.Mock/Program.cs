using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

var keyId = app.Configuration["Signing:KeyId"] ?? "paylink-dev";
var secret = app.Configuration["Signing:Secret"]
    ?? throw new InvalidOperationException("Signing:Secret is missing.");
var callbackDelay = int.TryParse(app.Configuration["Mock:CallbackDelaySeconds"], out var configured)
    ? configured : 5;
var allowedAmounts = new long[] { 500, 1000, 2000, 5000, 10000 };
var numbers = new HashSet<string>(StringComparer.Ordinal)
{
    "01012345678", "01112345678", "01212345678", "01512345678",
    "01000000000", "01000000001"
};
var payments = new ConcurrentDictionary<string, TopUpStoredResult>(StringComparer.OrdinalIgnoreCase);
var callbackTasks = new ConcurrentDictionary<string, Task>();

app.MapGet("/health", () => Results.Ok(new { service = "TopUpNet.Mock", status = "Healthy" }));

app.MapPost("/api/v2/inquiries", () =>
    Results.Json(new { code = "TU-501", message = "TopUpNet does not support bill inquiry." }, statusCode: 501));

app.MapPost("/api/v2/payments", async (HttpRequest request) =>
{
    if (!await HasValidSignature(request, keyId, secret))
        return Results.Json(new { code = "TU-401", message = "Invalid request signature." }, statusCode: 401);

    var input = await request.ReadFromJsonAsync<JsonElement>();
    var paymentRef = input.GetProperty("paymentRef").GetString() ?? "";
    var mobileNumber = input.GetProperty("mobileNumber").GetString() ?? "";
    var amountPiasters = input.GetProperty("amountPiasters").GetInt64();
    var callbackUrl = input.TryGetProperty("callbackUrl", out var callback) ? callback.GetString() : null;

    if (payments.TryGetValue(paymentRef, out var previous))
        return Results.Ok(previous.ClientResponse);
    if (!numbers.Contains(mobileNumber))
        return Results.Json(new { code = "TU-404", message = "Mobile number was not found." }, statusCode: 404);
    if (!allowedAmounts.Contains(amountPiasters))
        return Results.Json(new { code = "TU-422", message = "Amount is not an allowed top-up denomination." }, statusCode: 422);

    var failure = mobileNumber == "01000000000" ||
        request.Headers["X-Simulate-Failure"] == "true";
    var duplicate = mobileNumber == "01000000001" ||
        request.Headers["X-Simulate-Duplicate-Callback"] == "true";
    var stored = new TopUpStoredResult(
        new { status = "Accepted", providerReference = (string?)null, message = "Payment accepted." },
        failure,
        duplicate,
        callbackUrl);
    payments[paymentRef] = stored;

    if (!string.IsNullOrWhiteSpace(callbackUrl))
    {
        var task = SendCallbacksAsync(paymentRef, mobileNumber, callbackUrl, callbackDelay, keyId, secret);
        callbackTasks[paymentRef] = task;
    }
    return Results.Ok(stored.ClientResponse);
});

app.Run();

async Task SendCallbacksAsync(
    string paymentRef,
    string mobileNumber,
    string callbackUrl,
    int delaySeconds,
    string keyId,
    string secret)
{
    await Task.Delay(TimeSpan.FromSeconds(delaySeconds));
    if (!payments.TryGetValue(paymentRef, out var stored))
        return;
    var failed = stored.Failure;
    var payload = new
    {
        paymentRef,
        status = failed ? "Failed" : "Paid",
        providerReference = failed ? "TU-DECLINED" : "TU-" + Guid.NewGuid().ToString("N")[..12],
        message = failed ? "Top-up was declined." : "Top-up confirmed."
    };
    var body = JsonSerializer.Serialize(payload);
    var signature = Convert.ToHexString(HMACSHA256.HashData(
        Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body))).ToLowerInvariant();

    using var client = new HttpClient();
    async Task SendOneAsync()
    {
        using var callbackRequest = new HttpRequestMessage(HttpMethod.Post, callbackUrl);
        callbackRequest.Content = new StringContent(body, Encoding.UTF8, "application/json");
        callbackRequest.Headers.Add("X-TopUpNet-KeyId", keyId);
        callbackRequest.Headers.Add("X-TopUpNet-Signature", signature);
        await client.SendAsync(callbackRequest);
    }

    await SendOneAsync();

    if (stored.Duplicate)
        await SendOneAsync();

    payments[paymentRef] = stored with
    {
        ClientResponse = new
        {
            status = failed ? "Failed" : "Paid",
            providerReference = payload.providerReference,
            message = payload.message
        }
    };
}

static async Task<bool> HasValidSignature(HttpRequest request, string keyId, string secret)
{
    if (!string.Equals(request.Headers["X-TopUpNet-KeyId"].ToString(), keyId, StringComparison.Ordinal))
        return false;
    var supplied = request.Headers["X-TopUpNet-Signature"].ToString();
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

public sealed record TopUpStoredResult(
    object ClientResponse,
    bool Failure,
    bool Duplicate,
    string? CallbackUrl);
