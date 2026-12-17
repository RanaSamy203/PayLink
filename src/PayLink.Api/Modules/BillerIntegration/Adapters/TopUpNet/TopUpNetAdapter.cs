using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using PayLink.Api.Modules.BillerIntegration;
using PayLink.Api.Modules.BillerIntegration.Adapters;
using PayLink.Api.Modules.BillerIntegration.Contracts;

namespace PayLink.Api.Modules.BillerIntegration.Adapters.TopUpNet;

public sealed class TopUpNetAdapter(HttpClient httpClient, IOptions<BillerOptions> options) : IBillerAdapter
{
    public string BillerCode => "TopUpNet";

    public Task<BillerInquiryResult> InquireAsync(BillerInquiryRequest request, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("TopUpNet does not support bill inquiry.");

    public async Task<BillerPaymentResult> PayAsync(BillerPaymentRequest request, CancellationToken cancellationToken = default)
    {
        var response = await BillerHttp.PostJsonAsync(
            httpClient, $"{request.BaseUrl.TrimEnd('/')}/api/v2/payments",
            new
            {
                paymentRef = request.PaymentReference,
                inquiryRef = request.InquiryRef,
                mobileNumber = request.BillAccountRef,
                amountPiasters = BillerMath.ToPiasters(request.Amount),
                idempotencyRef = request.PaymentReference,
                callbackUrl = request.CallbackUrl
            },
            "X-TopUpNet-KeyId", "X-TopUpNet-Signature",
            options.Value.TopUpNet, request.Timeout, cancellationToken);

        if (response.Outcome == BillerHttpOutcome.TimedOut)
            return BillerPaymentResult.TimedOut();
        if ((int?)response.StatusCode is >= 400 and < 500)
            return BillerPaymentResult.Declined(response.Message);
        if (response.StatusCode is { } httpStatus && (int)httpStatus >= 500)
            return BillerPaymentResult.TimedOut();
        if (!response.IsSuccess)
            return BillerPaymentResult.TimedOut();

        try
        {
            using var document = JsonDocument.Parse(response.Body);
            var root = document.RootElement;
            var status = root.TryGetProperty("status", out var value) ? value.GetString() : null;
            var providerReference = root.TryGetProperty("providerReference", out var reference) ? reference.GetString() : null;
            var message = root.TryGetProperty("message", out var text) ? text.GetString() : null;
            return status?.ToLowerInvariant() switch
            {
                "paid" => BillerPaymentResult.Success(providerReference ?? request.PaymentReference),
                "accepted" => BillerPaymentResult.Pending(providerReference),
                "failed" => BillerPaymentResult.Declined(message ?? "TopUpNet declined the payment."),
                _ => BillerPaymentResult.Pending(providerReference)
            };
        }
        catch
        {
            return BillerPaymentResult.TimedOut();
        }
    }

    public static bool VerifyCallback(string body, string keyId, string signature, BillerCredentials credentials)
    {
        if (!string.Equals(keyId, credentials.KeyId, StringComparison.Ordinal))
            return false;
        var hash = Convert.ToHexString(HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(credentials.Secret), Encoding.UTF8.GetBytes(body))).ToLowerInvariant();
        var supplied = Encoding.UTF8.GetBytes(signature.ToLowerInvariant());
        var expected = Encoding.UTF8.GetBytes(hash);
        return supplied.Length == expected.Length &&
            CryptographicOperations.FixedTimeEquals(supplied, expected);
    }
}