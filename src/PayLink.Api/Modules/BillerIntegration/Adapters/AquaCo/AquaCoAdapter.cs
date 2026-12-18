using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PayLink.Api.Modules.BillerIntegration.Contracts;

namespace PayLink.Api.Modules.BillerIntegration.Adapters.AquaCo;

public class AquaCoAdapter : IBillerAdapter
{
    private readonly HttpClient _httpClient;
    private readonly IConfiguration _configuration;
    private readonly ILogger<AquaCoAdapter> _logger;

    public HttpClient HttpClient => _httpClient;

    public AquaCoAdapter(HttpClient httpClient, IConfiguration configuration, ILogger<AquaCoAdapter> logger)
    {
        _httpClient = httpClient;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task<BillerInquiryResult> InquireAsync(
        BillerInquiryRequest request,
        CancellationToken cancellationToken = default)
    {
        var body = JsonSerializer.Serialize(new { accountRef = request.BillAccountRef },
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
            {
                return new BillerInquiryResult
                {
                    IsSuccess = false,
                    FailureReason = GetError(responseBody)
                };
            }

            var result = JsonSerializer.Deserialize<AquaCoInquiryResponse>(
                responseBody, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            if (result is null)
            {
                return new BillerInquiryResult { IsSuccess = false, FailureReason = "Invalid AquaCo inquiry response." };
            }

            return new BillerInquiryResult
            {
                IsSuccess = true,
                InquiryReference = result.InquiryRef,
                Amount = Math.Round(result.OutstandingPiasters / 100m, 2)
            };
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "AquaCo inquiry request failed for account reference {AccountRef}", request.BillAccountRef);
            return new BillerInquiryResult { IsSuccess = false, FailureReason = "AquaCo service is temporarily unavailable." };
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "AquaCo inquiry request timed out for account reference {AccountRef}", request.BillAccountRef);
            return new BillerInquiryResult { IsSuccess = false, FailureReason = "AquaCo service is temporarily unavailable." };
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
            accountRef = request.BillAccountRef,
            amountPiasters = (long)Math.Round(request.Amount * 100m, MidpointRounding.AwayFromZero),
            idempotencyRef = request.PaymentReference
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using var message = new HttpRequestMessage(HttpMethod.Post, "api/v2/payments")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        if (request.SimulateFailure)
            message.Headers.Add("X-Simulate-Failure", "true");
        AddSignature(message, body);

        try
        {
            using var response = await _httpClient.SendAsync(message, cancellationToken);
            var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return new BillerPaymentResult { IsSuccess = false, FailureReason = GetError(responseBody) };
            }

            var result = JsonSerializer.Deserialize<AquaCoPaymentResponse>(
                responseBody, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            if (result is null)
            {
                return new BillerPaymentResult { IsSuccess = false, FailureReason = "Invalid AquaCo payment response." };
            }

            return result.Status.Equals("Paid", StringComparison.OrdinalIgnoreCase)
                ? new BillerPaymentResult { IsSuccess = true, BillerReference = result.ProviderReference }
                : new BillerPaymentResult
                {
                    IsSuccess = false,
                    BillerReference = result.ProviderReference,
                    FailureReason = result.Message
                };
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "AquaCo payment request failed for payment reference {PaymentRef}", request.PaymentReference);
            return new BillerPaymentResult { IsSuccess = false, FailureReason = "AquaCo service is temporarily unavailable." };
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "AquaCo payment request timed out for payment reference {PaymentRef}", request.PaymentReference);
            return new BillerPaymentResult { IsSuccess = false, FailureReason = "AquaCo service is temporarily unavailable." };
        }
    }

    private void AddSignature(HttpRequestMessage message, string body)
    {
        var keyId = _configuration["Billers:AquaCo:KeyId"] ?? "paylink-dev";
        var secret = _configuration["Billers:AquaCo:Secret"] ??
            "PayLink_Aqua_Local_Development_Secret_2026!";
        var signature = Convert.ToHexString(
            HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body))).ToLowerInvariant();
        message.Headers.Add("X-AquaCo-KeyId", keyId);
        message.Headers.Add("X-AquaCo-Signature", signature);
    }

    private static string GetError(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.TryGetProperty("message", out var message))
                return message.GetString() ?? "AquaCo request failed.";
        }
        catch (JsonException)
        {
        }
        return "AquaCo request failed.";
    }

    private sealed record AquaCoInquiryResponse(
        string? InquiryRef,
        string? AccountRef,
        string? CustomerLabel,
        long OutstandingPiasters,
        string? Currency,
        string? BillingPeriod,
        string? Status);

    private sealed record AquaCoPaymentResponse(
        string PaymentRef,
        string Status,
        string? ProviderReference,
        string? Message);
}
