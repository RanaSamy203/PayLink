using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using PayLink.Api.Modules.BillerIntegration;
using PayLink.Api.Modules.BillerIntegration.Adapters;
using PayLink.Api.Modules.BillerIntegration.Contracts;

namespace PayLink.Api.Modules.BillerIntegration.Adapters.ElectroCo;

public sealed class ElectroCoAdapter(HttpClient httpClient, IOptions<BillerOptions> options) : IBillerAdapter
{
    public string BillerCode => "ElectroCo";

    public async Task<BillerInquiryResult> InquireAsync(BillerInquiryRequest request, CancellationToken cancellationToken = default)
    {
        var response = await BillerHttp.PostJsonAsync(
            httpClient, $"{request.BaseUrl.TrimEnd('/')}/api/v2/inquiries",
            new { meterRef = request.BillAccountRef },
            "X-ElectroCo-KeyId", "X-ElectroCo-Signature",
            options.Value.ElectroCo, request.Timeout, cancellationToken);

        if (response.Outcome == BillerHttpOutcome.TimedOut)
            return new BillerInquiryResult(false, 0m, null, null, null, true);
        if (response.StatusCode is { } status && (int)status == 404)
            return new BillerInquiryResult(false, 0m, null, null, "Meter was not found.");
        if (!response.IsSuccess)
            return new BillerInquiryResult(false, 0m, null, null, response.Message);

        try
        {
            using var document = JsonDocument.Parse(response.Body);
            var root = document.RootElement;
            var piasters = root.GetProperty("outstandingPiasters").GetInt64();
            return new BillerInquiryResult(
                true,
                decimal.Divide(piasters, 100m),
                root.TryGetProperty("customerLabel", out var label) ? label.GetString() : null,
                root.TryGetProperty("inquiryRef", out var reference) ? reference.GetString() : null,
                null);
        }
        catch
        {
            return new BillerInquiryResult(false, 0m, null, null, "Malformed biller response.");
        }
    }

    public async Task<BillerPaymentResult> PayAsync(BillerPaymentRequest request, CancellationToken cancellationToken = default)
    {
        var piasters = BillerMath.ToPiasters(request.Amount);
        var response = await BillerHttp.PostJsonAsync(
            httpClient, $"{request.BaseUrl.TrimEnd('/')}/api/v2/payments",
            new
            {
                paymentRef = request.PaymentReference,
                inquiryRef = request.InquiryRef,
                meterRef = request.BillAccountRef,
                amountPiasters = piasters,
                idempotencyRef = request.PaymentReference
            },
            "X-ElectroCo-KeyId", "X-ElectroCo-Signature",
            options.Value.ElectroCo, request.Timeout, cancellationToken);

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
                "failed" => BillerPaymentResult.Declined(message ?? "ElectroCo declined the payment."),
                _ => BillerPaymentResult.TimedOut()
            };
        }
        catch
        {
            return BillerPaymentResult.TimedOut();
        }
    }
}
