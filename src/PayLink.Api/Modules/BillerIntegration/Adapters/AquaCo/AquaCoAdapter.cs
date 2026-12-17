using System.Xml.Linq;
using Microsoft.Extensions.Options;
using PayLink.Api.Modules.BillerIntegration;
using PayLink.Api.Modules.BillerIntegration.Adapters;
using PayLink.Api.Modules.BillerIntegration.Contracts;

namespace PayLink.Api.Modules.BillerIntegration.Adapters.AquaCo;

public sealed class AquaCoAdapter(HttpClient httpClient, IOptions<BillerOptions> options) : IBillerAdapter
{
    public string BillerCode => "AquaCo";

    public async Task<BillerInquiryResult> InquireAsync(BillerInquiryRequest request, CancellationToken cancellationToken = default)
    {
        var xml = new XDocument(new XElement("InquiryRequest",
            new XElement("AccountRef", request.BillAccountRef))).ToString(SaveOptions.DisableFormatting);
        var response = await BillerHttp.PostAsync(
            httpClient, $"{request.BaseUrl.TrimEnd('/')}/api/v2/inquiries", xml, "application/xml",
            "X-AquaCo-KeyId", "X-AquaCo-Signature", options.Value.AquaCo, request.Timeout, cancellationToken);

        if (response.Outcome == BillerHttpOutcome.TimedOut)
            return new BillerInquiryResult(false, 0m, null, null, null, true);
        if (!response.IsSuccess)
            return new BillerInquiryResult(false, 0m, null, null, response.Message);

        try
        {
            var root = XDocument.Parse(response.Body).Root!;
            var piasters = (decimal)root.Element("OutstandingPiasters")!;
            return new BillerInquiryResult(true, decimal.Divide(piasters, 100m),
                root.Element("CustomerLabel")?.Value,
                root.Element("InquiryRef")?.Value,
                null);
        }
        catch
        {
            return new BillerInquiryResult(false, 0m, null, null, "Malformed biller response.");
        }
    }

    public async Task<BillerPaymentResult> PayAsync(BillerPaymentRequest request, CancellationToken cancellationToken = default)
    {
        var xml = new XDocument(new XElement("PaymentRequest",
            new XElement("PaymentRef", request.PaymentReference),
            new XElement("InquiryRef", request.InquiryRef),
            new XElement("AccountRef", request.BillAccountRef),
            new XElement("AmountPiasters", BillerMath.ToPiasters(request.Amount)),
            new XElement("IdempotencyRef", request.PaymentReference))).ToString(SaveOptions.DisableFormatting);

        var response = await BillerHttp.PostAsync(
            httpClient, $"{request.BaseUrl.TrimEnd('/')}/api/v2/payments", xml, "application/xml",
            "X-AquaCo-KeyId", "X-AquaCo-Signature", options.Value.AquaCo, request.Timeout, cancellationToken);

        if (response.Outcome == BillerHttpOutcome.TimedOut)
            return BillerPaymentResult.TimedOut();
        if ((int?)response.StatusCode is >= 400 and < 500)
        {
            try
            {
                var root = XDocument.Parse(response.Body).Root;
                var code = root?.Element("Code")?.Value;
                var message = root?.Element("Message")?.Value;
                return BillerPaymentResult.Declined(string.IsNullOrWhiteSpace(code) ? (message ?? "AquaCo declined the payment.") : $"{code}: {message}");
            }
            catch
            {
                return BillerPaymentResult.Declined("AquaCo declined the payment.");
            }
        }
        if (response.StatusCode is { } status && (int)status >= 500)
            return BillerPaymentResult.TimedOut();
        if (!response.IsSuccess)
            return BillerPaymentResult.TimedOut();

        try
        {
            var root = XDocument.Parse(response.Body).Root!;
            var statusText = root.Element("Status")?.Value;
            var reference = root.Element("ProviderReference")?.Value;
            var message = root.Element("Message")?.Value;
            return statusText?.ToLowerInvariant() switch
            {
                "paid" => BillerPaymentResult.Success(reference ?? request.PaymentReference),
                "failed" => BillerPaymentResult.Declined(message ?? "AquaCo declined the payment."),
                _ => BillerPaymentResult.TimedOut()
            };
        }
        catch
        {
            return BillerPaymentResult.TimedOut();
        }
    }
}
