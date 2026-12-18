using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;

var builder = WebApplication.CreateBuilder(args);

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy =
        JsonNamingPolicy.CamelCase;
});

var app = builder.Build();

// Signing configuration
var signingKeyId = app.Configuration["Signing:KeyId"] ?? "paylink-dev";

var signingSecret = app.Configuration["Signing:Secret"]
    ?? throw new InvalidOperationException(
        "Signing:Secret is missing."
    );

Console.WriteLine($"Signing KeyId: {signingKeyId}");
Console.WriteLine($"Signing Secret Length: {signingSecret.Length}");

// Mock data
var inquiries = new Dictionary<string, InquiryData>(
    StringComparer.OrdinalIgnoreCase)
{
    ["20001"] = new("20001", "Mona Farouk", 8250, "2026-11"),
    ["20002"] = new("20002", "Khaled Nabil", 21900, "2026-11")
};

var payments = new ConcurrentDictionary<string, PaymentResponse>();

// Health Check
app.MapGet("/health", () =>
{
    return Results.Ok(new
    {
        service = "AquaCo.Mock",
        status = "Healthy"
    });
});

// Inquiry API
app.MapPost("/api/v2/inquiries", async (HttpRequest request) =>
{
    if (!await HasValidSignature(
        request, signingKeyId, signingSecret))
    {
        return Results.Json(
            new
            {
                code = "AQ-401",
                message = "Invalid request signature."
            },
            statusCode: StatusCodes.Status401Unauthorized
        );
    }

    var input = await request.ReadFromJsonAsync<InquiryRequest>();

    if (input is null ||
        string.IsNullOrWhiteSpace(input.AccountRef))
    {
        return Results.BadRequest(new
        {
            code = "AQ-400",
            message = "accountRef is required."
        });
    }

    if (!inquiries.TryGetValue(input.AccountRef, out var bill))
    {
        return Results.NotFound(new
        {
            code = "AQ-404",
            message = "Account was not found."
        });
    }

    return Results.Ok(new InquiryResponse(
        Guid.NewGuid().ToString("N"),
        bill.AccountRef,
        bill.CustomerName,
        bill.OutstandingPiasters,
        "EGP",
        bill.BillingPeriod,
        "Outstanding"
    ));
});

// Payment API
app.MapPost("/api/v2/payments", async (HttpRequest request) =>
{
    if (!await HasValidSignature(
        request, signingKeyId, signingSecret))
    {
        return Results.Json(
            new
            {
                code = "AQ-401",
                message = "Invalid request signature."
            },
            statusCode: StatusCodes.Status401Unauthorized
        );
    }

    var input = await request.ReadFromJsonAsync<PaymentRequest>();

    if (input is null ||
        string.IsNullOrWhiteSpace(input.PaymentRef) ||
        string.IsNullOrWhiteSpace(input.AccountRef) ||
        input.AmountPiasters <= 0)
    {
        return Results.BadRequest(new
        {
            code = "AQ-400",
            message = "Invalid payment request."
        });
    }

    // Idempotency
    if (payments.TryGetValue(input.PaymentRef, out var previous))
    {
        return Results.Ok(previous);
    }

    if (!inquiries.TryGetValue(input.AccountRef, out var bill))
    {
        return Results.NotFound(new
        {
            code = "AQ-404",
            message = "Account was not found."
        });
    }

    if (input.AmountPiasters > bill.OutstandingPiasters)
    {
        return Results.BadRequest(new
        {
            code = "AQ-422",
            message = "Amount exceeds outstanding bill."
        });
    }

    var simulatedFailure =
        request.Headers["X-Simulate-Failure"] == "true";

    var result = new PaymentResponse(
        input.PaymentRef,
        simulatedFailure ? "Failed" : "Paid",
        simulatedFailure
            ? "AQ-DECLINED"
            : "AQ-" + Guid.NewGuid().ToString("N")[..12],
        simulatedFailure
            ? "Payment was declined by the mock biller."
            : "Payment confirmed."
    );

    var stored = payments.GetOrAdd(input.PaymentRef, result);

    await SimulateDelayAsync(request);

    return Results.Ok(stored);
});

app.Run();

// Slow biller simulation: header X-Simulate-Delay-Seconds (1 to 60).
// The payment is already recorded when the delay starts, so a caller that gave up
// can ask again with the same PaymentRef and gets the recorded result.
static async Task SimulateDelayAsync(HttpRequest request)
{
    if (int.TryParse(request.Headers["X-Simulate-Delay-Seconds"], out var seconds)
        && seconds is > 0 and <= 60)
    {
        try
        {
            await Task.Delay(
                TimeSpan.FromSeconds(seconds),
                request.HttpContext.RequestAborted);
        }
        catch (OperationCanceledException)
        {
            // The caller closed the connection (its timeout). Nothing else to do.
        }
    }
}

// Signature Validation
static async Task<bool> HasValidSignature(
    HttpRequest request,
    string expectedKeyId,
    string secret)
{
    var receivedKeyId =
        request.Headers["X-AquaCo-KeyId"].ToString();

    if (!string.Equals(
        receivedKeyId,
        expectedKeyId,
        StringComparison.Ordinal))
    {
        Console.WriteLine("Authentication failed: KeyId mismatch.");
        return false;
    }

    var suppliedSignature =
        request.Headers["X-AquaCo-Signature"].ToString();

    if (string.IsNullOrWhiteSpace(suppliedSignature))
    {
        Console.WriteLine("Authentication failed: Signature missing.");
        return false;
    }

    request.EnableBuffering();
    request.Body.Position = 0;

    using var reader = new StreamReader(
        request.Body,
        Encoding.UTF8,
        leaveOpen: true
    );

    var body = await reader.ReadToEndAsync();

    request.Body.Position = 0;

    var key = Encoding.UTF8.GetBytes(secret);
    var payload = Encoding.UTF8.GetBytes(body);

    var hash = HMACSHA256.HashData(key, payload);

    var expectedSignature =
        Convert.ToHexString(hash).ToLowerInvariant();

    var suppliedBytes =
        Encoding.UTF8.GetBytes(suppliedSignature.ToLowerInvariant());

    var expectedBytes =
        Encoding.UTF8.GetBytes(expectedSignature);

    var isValid =
        suppliedBytes.Length == expectedBytes.Length &&
        CryptographicOperations.FixedTimeEquals(
            expectedBytes,
            suppliedBytes
        );

    Console.WriteLine(
        isValid
            ? "Signature validation successful."
            : "Authentication failed: Invalid signature."
    );

    return isValid;
}

// Models
record InquiryRequest(string AccountRef);

record InquiryResponse(
    string InquiryRef,
    string AccountRef,
    string CustomerLabel,
    long OutstandingPiasters,
    string Currency,
    string BillingPeriod,
    string Status
);

record PaymentRequest(
    string PaymentRef,
    string InquiryRef,
    string AccountRef,
    long AmountPiasters,
    string IdempotencyRef
);

record PaymentResponse(
    string PaymentRef,
    string Status,
    string ProviderReference,
    string Message
);

record InquiryData(
    string AccountRef,
    string CustomerName,
    long OutstandingPiasters,
    string BillingPeriod
);