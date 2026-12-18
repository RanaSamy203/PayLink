using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PayLink.Api.Modules.BillerIntegration.Contracts;

namespace PayLink.Api.Modules.BillerIntegration.Adapters.TopUpNet;

public class TopUpNetAdapter : IBillerAdapter
{
    private readonly HttpClient _httpClient;
    private readonly IConfiguration _configuration;
    private readonly ILogger<TopUpNetAdapter> _logger;

    public HttpClient HttpClient => _httpClient;

    public TopUpNetAdapter(HttpClient httpClient, IConfiguration configuration, ILogger<TopUpNetAdapter> logger)
    {
        _httpClient = httpClient;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task<BillerInquiryResult> InquireAsync(
        BillerInquiryRequest request,
        CancellationToken cancellationToken = default)
    {
        var body = JsonSerializer.Serialize(new { mobileNumber = request.BillAccountRef },
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using var message = new HttpRequestMessage(HttpMethod.Post, "api/v2/inquiries")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        AddSignature(message, body);

        try
        {
            using var response = await _httpClient.SendAsync(message, cancellationToken);
            var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
                return new BillerInquiryResult { IsSuccess = false, FailureReason = GetError(responseBody) };

            var result = JsonSerializer.Deserialize<TopUpInquiryResponse>(
                responseBody, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            if (result is null)
                return new BillerInquiryResult { IsSuccess = false, FailureReason = "Invalid TopUpNet inquiry response." };

            return new BillerInquiryResult
            {
                IsSuccess = true,
                InquiryReference = result.InquiryRef,
                Amount = 0,
                Operator = result.Operator,
                AllowedAmounts = result.AllowedAmountsPiasters?
                    .Select(piasters => Math.Round(piasters / 100m, 2))
                    .ToArray()
            };
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "TopUpNet inquiry request failed for mobile number {MobileNumber}", request.BillAccountRef);
            return new BillerInquiryResult { IsSuccess = false, FailureReason = "TopUpNet service is temporarily unavailable." };
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "TopUpNet inquiry request timed out for mobile number {MobileNumber}", request.BillAccountRef);
            return new BillerInquiryResult { IsSuccess = false, FailureReason = "TopUpNet service is temporarily unavailable." };
        }
    }

    public async Task<BillerPaymentResult> PayAsync(
        BillerPaymentRequest request,
        CancellationToken cancellationToken = default)
    {
        var body = JsonSerializer.Serialize(new
        {
            paymentRef = request.PaymentReference,
            inquiryRef = request.InquiryReference,
            mobileNumber = request.BillAccountRef,
            amountPiasters = (long)Math.Round(request.Amount * 100m, MidpointRounding.AwayFromZero),
            idempotencyRef = request.PaymentReference
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using var message = new HttpRequestMessage(HttpMethod.Post, "api/v2/payments")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        if (request.SimulateFailure)
            message.Headers.Add("X-Simulate-Failure", "true");
        if (request.SimulateAsync)
            message.Headers.Add("X-Simulate-Async", "true");
        AddSignature(message, body);

        try
        {
            using var response = await _httpClient.SendAsync(message, cancellationToken);
            var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
                return new BillerPaymentResult { IsSuccess = false, FailureReason = GetError(responseBody) };

            var result = JsonSerializer.Deserialize<TopUpPaymentResponse>(
                responseBody, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            if (result is null)
                return new BillerPaymentResult { IsSuccess = false, FailureReason = "Invalid TopUpNet payment response." };

            if (result.Status.Equals("Paid", StringComparison.OrdinalIgnoreCase))
                return new BillerPaymentResult { IsSuccess = true, BillerReference = result.ProviderReference };
            if (result.Status.Equals("Accepted", StringComparison.OrdinalIgnoreCase))
                return new BillerPaymentResult { IsPending = true, BillerReference = result.ProviderReference };
            return new BillerPaymentResult
            {
                IsSuccess = false,
                BillerReference = result.ProviderReference,
                FailureReason = result.Message
            };
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "TopUpNet payment request failed for payment reference {PaymentRef}", request.PaymentReference);
            return new BillerPaymentResult { IsSuccess = false, FailureReason = "TopUpNet service is temporarily unavailable." };
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "TopUpNet payment request timed out for payment reference {PaymentRef}", request.PaymentReference);
            return new BillerPaymentResult { IsSuccess = false, FailureReason = "TopUpNet service is temporarily unavailable." };
        }
    }

    private void AddSignature(HttpRequestMessage message, string body)
    {
        var keyId = _configuration["Billers:TopUpNet:KeyId"] ?? "paylink-dev";
        var secret = _configuration["Billers:TopUpNet:Secret"] ??
            "PayLink_TopUpNet_Local_Development_Secret_2026!";
        var signature = Convert.ToHexString(
            HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body))).ToLowerInvariant();
        message.Headers.Add("X-TopUpNet-KeyId", keyId);
        message.Headers.Add("X-TopUpNet-Signature", signature);
    }

    private static string GetError(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.TryGetProperty("message", out var message))
                return message.GetString() ?? "TopUpNet request failed.";
        }
        catch (JsonException)
        {
        }
        return "TopUpNet request failed.";
    }

    private sealed record TopUpInquiryResponse(
        string? InquiryRef,
        string? MobileNumber,
        string? Operator,
        long[] AllowedAmountsPiasters,
        string? Currency,
        string? Status);

    private sealed record TopUpPaymentResponse(
        string PaymentRef,
        string Status,
        string? ProviderReference,
        string? Message);
}