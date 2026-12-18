using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PayLink.Api.Modules.BillerIntegration.Contracts;

namespace PayLink.Api.Modules.BillerIntegration.Adapters.ElectroCo;

public class ElectroCoAdapter : IBillerAdapter
{
    private readonly HttpClient _httpClient;
    private readonly IConfiguration _configuration;

    public HttpClient HttpClient => _httpClient;

    public ElectroCoAdapter(HttpClient httpClient, IConfiguration configuration)
    {
        _httpClient = httpClient;
        _configuration = configuration;
    }

    public async Task<BillerInquiryResult> InquireAsync(
        BillerInquiryRequest request,
        CancellationToken cancellationToken = default)
    {
        var body = JsonSerializer.Serialize(new { meterRef = request.BillAccountRef },
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using var message = new HttpRequestMessage(HttpMethod.Post, "api/v2/inquiries")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        AddSignature(message, body);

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

        var result = JsonSerializer.Deserialize<ElectroCoInquiryResponse>(
            responseBody, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        if (result is null)
        {
            return new BillerInquiryResult { IsSuccess = false, FailureReason = "Invalid ElectroCo inquiry response." };
        }

        return new BillerInquiryResult
        {
            IsSuccess = true,
            InquiryReference = result.InquiryRef,
            Amount = Math.Round(result.OutstandingPiasters / 100m, 2)
        };
    }

    public async Task<BillerPaymentResult> PayAsync(
        BillerPaymentRequest request,
        CancellationToken cancellationToken = default)
    {
        var body = JsonSerializer.Serialize(new
        {
            paymentRef = request.PaymentReference,
            inquiryRef = request.InquiryReference,
            meterRef = request.BillAccountRef,
            amountPiasters = (long)Math.Round(request.Amount * 100m, MidpointRounding.AwayFromZero),
            idempotencyRef = request.PaymentReference
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        using var message = new HttpRequestMessage(HttpMethod.Post, "api/v2/payments")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        AddSignature(message, body);

        using var response = await _httpClient.SendAsync(message, cancellationToken);
        var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            return new BillerPaymentResult
            {
                IsSuccess = false,
                FailureReason = GetError(responseBody)
            };
        }

        var result = JsonSerializer.Deserialize<ElectroCoPaymentResponse>(
            responseBody, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        if (result is null)
        {
            return new BillerPaymentResult { IsSuccess = false, FailureReason = "Invalid ElectroCo payment response." };
        }

        if (result.Status.Equals("Paid", StringComparison.OrdinalIgnoreCase))
        {
            return new BillerPaymentResult { IsSuccess = true, BillerReference = result.ProviderReference };
        }

        return new BillerPaymentResult
        {
            IsSuccess = false,
            BillerReference = result.ProviderReference,
            FailureReason = result.Message
        };
    }

    private void AddSignature(HttpRequestMessage message, string body)
    {
        var keyId = _configuration["Billers:ElectroCo:KeyId"] ?? "paylink-dev";
        var secret = _configuration["Billers:ElectroCo:Secret"] ??
            "PayLink_Local_Development_Secret_2026!";
        var signature = Convert.ToHexString(
            HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body))).ToLowerInvariant();
        message.Headers.Add("X-ElectroCo-KeyId", keyId);
        message.Headers.Add("X-ElectroCo-Signature", signature);
    }

    private static string GetError(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.TryGetProperty("message", out var message))
            {
                return message.GetString() ?? "ElectroCo request failed.";
            }
        }
        catch (JsonException)
        {
        }

        return "ElectroCo request failed.";
    }

    private sealed record ElectroCoInquiryResponse(
        string? InquiryRef,
        string? MeterRef,
        string? CustomerLabel,
        long OutstandingPiasters,
        string? Currency,
        string? Status);

    private sealed record ElectroCoPaymentResponse(
        string PaymentRef,
        string Status,
        string? ProviderReference,
        string? Message);
}
