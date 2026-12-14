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

// Mock data: top-up has no outstanding bill,
// each number allows a fixed set of denominations.
var allowedAmounts = new long[] { 500, 1000, 2000, 5000, 10000 };

var numbers = new Dictionary<string, NumberData>(
    StringComparer.OrdinalIgnoreCase)
{
    ["01012345678"] = new("01012345678", "Vodafone", allowedAmounts),
    ["01112345678"] = new("01112345678", "e&", allowedAmounts),
    ["01212345678"] = new("01212345678", "Orange", allowedAmounts),
    ["01512345678"] = new("01512345678", "WE", allowedAmounts)
};

var payments = new ConcurrentDictionary<string, PaymentResponse>();

// Health Check
app.MapGet("/health", () =>
{
    return Results.Ok(new
    {
        service = "TopUpNet.Mock",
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
                code = "TU-401",
                message = "Invalid request signature."
            },
            statusCode: StatusCodes.Status401Unauthorized
        );
    }

    var input = await request.ReadFromJsonAsync<InquiryRequest>();

    if (input is null ||
        string.IsNullOrWhiteSpace(input.MobileNumber))
    {
        return Results.BadRequest(new
        {
            code = "TU-400",
            message = "mobileNumber is required."
        });
    }

    if (!numbers.TryGetValue(input.MobileNumber, out var number))
    {
        return Results.NotFound(new
        {
            code = "TU-404",
            message = "Mobile number was not found."
        });
    }

    return Results.Ok(new InquiryResponse(
        Guid.NewGuid().ToString("N"),
        number.MobileNumber,
        number.Operator,
        number.AllowedAmountsPiasters,
        "EGP",
        "Eligible"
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
                code = "TU-401",
                message = "Invalid request signature."
            },
            statusCode: StatusCodes.Status401Unauthorized
        );
    }

    var input = await request.ReadFromJsonAsync<PaymentRequest>();

    if (input is null ||
        string.IsNullOrWhiteSpace(input.PaymentRef) ||
        string.IsNullOrWhiteSpace(input.MobileNumber) ||
        input.AmountPiasters <= 0)
    {
        return Results.BadRequest(new
        {
            code = "TU-400",
            message = "Invalid payment request."
        });
    }

    // Idempotency
    if (payments.TryGetValue(input.PaymentRef, out var previous))
    {
        return Results.Ok(previous);
    }

    if (!numbers.TryGetValue(input.MobileNumber, out var number))
    {
        return Results.NotFound(new
        {
            code = "TU-404",
            message = "Mobile number was not found."
        });
    }

    if (!number.AllowedAmountsPiasters.Contains(input.AmountPiasters))
    {
        return Results.BadRequest(new
        {
            code = "TU-422",
            message = "Amount is not an allowed top-up denomination."
        });
    }

    var simulatedFailure =
        request.Headers["X-Simulate-Failure"] == "true";

    var result = new PaymentResponse(
        input.PaymentRef,
        simulatedFailure ? "Failed" : "Paid",
        simulatedFailure
            ? "TU-DECLINED"
            : "TU-" + Guid.NewGuid().ToString("N")[..12],
        simulatedFailure
            ? "Top-up was declined by the mock operator."
            : "Top-up confirmed."
    );

    var stored = payments.GetOrAdd(input.PaymentRef, result);

    return Results.Ok(stored);
});

app.Run();

// Signature Validation
static async Task<bool> HasValidSignature(
    HttpRequest request,
    string expectedKeyId,
    string secret)
{
    var receivedKeyId =
        request.Headers["X-TopUpNet-KeyId"].ToString();

    if (!string.Equals(
        receivedKeyId,
        expectedKeyId,
        StringComparison.Ordinal))
    {
        Console.WriteLine("Authentication failed: KeyId mismatch.");
        return false;
    }

    var suppliedSignature =
        request.Headers["X-TopUpNet-Signature"].ToString();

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
record InquiryRequest(string MobileNumber);

record InquiryResponse(
    string InquiryRef,
    string MobileNumber,
    string Operator,
    long[] AllowedAmountsPiasters,
    string Currency,
    string Status
);

record PaymentRequest(
    string PaymentRef,
    string InquiryRef,
    string MobileNumber,
    long AmountPiasters,
    string IdempotencyRef
);

record PaymentResponse(
    string PaymentRef,
    string Status,
    string ProviderReference,
    string Message
);

record NumberData(
    string MobileNumber,
    string Operator,
    long[] AllowedAmountsPiasters
);