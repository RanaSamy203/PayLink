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

builder.Services.AddHttpClient();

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

    // Asynchronous mode (like the real TopUpNet): answer "Accepted" now and send the
    // final result to the callback URL later, optionally more than once (hard case 6).
    // Turn it on for every payment with Simulate:Async=true, or per request with the
    // header X-Simulate-Async: true. The URL comes from the header X-Callback-Url
    // or from Simulate:CallbackUrl.
    var asyncMode = request.Headers["X-Simulate-Async"] == "true"
        || app.Configuration.GetValue<bool>("Simulate:Async");

    if (asyncMode && ReferenceEquals(stored, result))
    {
        var callbackUrl = request.Headers["X-Callback-Url"].ToString();
        if (string.IsNullOrWhiteSpace(callbackUrl))
        {
            callbackUrl = app.Configuration["Simulate:CallbackUrl"] ?? string.Empty;
        }

        var delaySeconds = int.TryParse(
            request.Headers["X-Simulate-Callback-Delay-Seconds"], out var d) && d >= 0
            ? d
            : app.Configuration.GetValue("Simulate:CallbackDelaySeconds", 2);

        var count = int.TryParse(
            request.Headers["X-Simulate-Callback-Count"], out var c) && c is >= 1 and <= 5
            ? c
            : app.Configuration.GetValue("Simulate:CallbackCount", 1);

        var accepted = result with
        {
            Status = "Accepted",
            Message = "Top-up accepted. The result will be sent to the callback URL."
        };
        payments[input.PaymentRef] = accepted;

        var httpFactory = app.Services.GetRequiredService<IHttpClientFactory>();
        _ = Task.Run(() => SendCallbacksAsync(
            httpFactory, payments, result, callbackUrl,
            TimeSpan.FromSeconds(delaySeconds), count,
            signingKeyId, signingSecret));

        return Results.Ok(accepted);
    }

    await SimulateDelayAsync(request);

    return Results.Ok(stored);
});

app.Run();

// Slow biller simulation: header X-Simulate-Delay-Seconds (1 to 60).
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

// Sends the final result to the callback URL, signed like every other request.
// The stored result is updated first, so asking again with the same PaymentRef
// returns the final status.
static async Task SendCallbacksAsync(
    IHttpClientFactory httpFactory,
    ConcurrentDictionary<string, PaymentResponse> payments,
    PaymentResponse final,
    string callbackUrl,
    TimeSpan delay,
    int count,
    string keyId,
    string secret)
{
    try
    {
        await Task.Delay(delay);
        payments[final.PaymentRef] = final;

        if (string.IsNullOrWhiteSpace(callbackUrl))
        {
            Console.WriteLine(
                $"No callback URL for {final.PaymentRef}; result stored only.");
            return;
        }

        var body = JsonSerializer.Serialize(
            final, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var signature = Convert.ToHexString(
            HMACSHA256.HashData(
                Encoding.UTF8.GetBytes(secret),
                Encoding.UTF8.GetBytes(body))).ToLowerInvariant();

        var client = httpFactory.CreateClient();

        for (var i = 1; i <= count; i++)
        {
            using var message = new HttpRequestMessage(
                HttpMethod.Post, callbackUrl)
            {
                Content = new StringContent(
                    body, Encoding.UTF8, "application/json")
            };
            message.Headers.Add("X-TopUpNet-KeyId", keyId);
            message.Headers.Add("X-TopUpNet-Signature", signature);

            var response = await client.SendAsync(message);
            Console.WriteLine(
                $"Callback {i}/{count} for {final.PaymentRef} -> {(int)response.StatusCode}");
        }
    }
    catch (Exception ex)
    {
        Console.WriteLine(
            $"Callback for {final.PaymentRef} failed: {ex.Message}");
    }
}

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