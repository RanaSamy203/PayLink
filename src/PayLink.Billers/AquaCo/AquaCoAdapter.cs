using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PayLink.Billers.Contracts;
using PayLink.Billers.Infrastructure;

namespace PayLink.Billers.AquaCo;

/// <summary>SOAP-style XML over HTTP. Slow (2-4 s) and has its own error codes.</summary>
public sealed class AquaCoAdapter : IBillerAdapter
{
    public const string Code = "AQUACO";

    // NOTE: codes and element names are assumptions - align them with the instructors' mock contract.
    private static readonly IReadOnlyDictionary<string, string> Reasons = new Dictionary<string, string>
    {
        ["101"] = "Subscriber number not found",
        ["102"] = "Payment amount is higher than the bill amount",
        ["103"] = "Bill is already paid",
        ["199"] = "Water company system error"
    };

    private readonly HttpClient _http;
    private readonly TimeSpan _timeout;
    private readonly ILogger<AquaCoAdapter> _log;

    public AquaCoAdapter(HttpClient http, IOptions<BillersOptions> options, ILogger<AquaCoAdapter> log)
    {
        _http = http;
        _log = log;
        _timeout = TimeSpan.FromSeconds(options.Value.TimeoutSeconds);
    }

    public string BillerCode => Code;
    public bool SupportsLiveInquiry => true;

    public Task<BillInquiryResult> InquireAsync(BillInquiryRequest request, CancellationToken ct = default) =>
        Guard.RunAsync(_timeout, ct, async t =>
        {
            var doc = await CallAsync(new XElement("GetBill", new XElement("SubscriberNo", request.AccountRef)), t);
            var code = Val(doc, "Code");
            if (code is null) throw new FormatException("Missing Code");
            if (code != "0") return BillInquiryResult.Fail(code, Describe(code, doc));
            return BillInquiryResult.Ok(decimal.Parse(Val(doc, "Amount")!, CultureInfo.InvariantCulture),
                Val(doc, "CustomerName"), Val(doc, "BillNumber"));
        }, reason => BillInquiryResult.Fail("BILLER_UNAVAILABLE", $"Biller unavailable ({reason})"),
        _log, "AquaCo inquiry");

    public Task<BillerPaymentResult> PayAsync(BillerPaymentRequest request, CancellationToken ct = default) =>
        Guard.RunAsync(_timeout, ct, async t =>
        {
            var doc = await CallAsync(new XElement("PayBill",
                new XElement("Reference", request.PaymentReference),
                new XElement("SubscriberNo", request.AccountRef),
                new XElement("Amount", request.Amount.ToString("F2", CultureInfo.InvariantCulture))), t);
            var code = Val(doc, "Code");
            if (code is null) return BillerPaymentResult.Unknown("AquaCo answer had no code");
            return code == "0"
                ? BillerPaymentResult.Confirmed(Val(doc, "TransactionId"))
                : BillerPaymentResult.Refused(code, Describe(code, doc));
        }, reason => BillerPaymentResult.Unknown($"AquaCo did not answer in time ({reason})"),
        _log, "AquaCo payment");

    public Task<BillerPaymentResult> QueryStatusAsync(string paymentReference, CancellationToken ct = default) =>
        Guard.RunAsync(_timeout, ct, async t =>
        {
            var doc = await CallAsync(new XElement("QueryPayment", new XElement("Reference", paymentReference)), t);
            var code = Val(doc, "Code");
            if (code == "0") return BillerPaymentResult.Confirmed(Val(doc, "TransactionId"));
            if (code is not null && Reasons.ContainsKey(code)) return BillerPaymentResult.Refused(code, Describe(code, doc));
            return BillerPaymentResult.Unknown($"Status query returned code '{code}'");
        }, reason => BillerPaymentResult.Unknown($"Status query failed ({reason})"),
        _log, "AquaCo status");

    private async Task<XDocument> CallAsync(XElement operation, CancellationToken t)
    {
        var xml = new XDocument(new XElement("Envelope", new XElement("Body", operation)))
            .ToString(SaveOptions.DisableFormatting);
        using var msg = new HttpRequestMessage(HttpMethod.Post, "soap")
        {
            Content = new StringContent(xml, Encoding.UTF8, "text/xml")
        };
        using var resp = await _http.SendAsync(msg, t);
        var body = await resp.Content.ReadAsStringAsync(t);
        if ((int)resp.StatusCode >= 500) throw new HttpRequestException($"HTTP {(int)resp.StatusCode}");
        return XDocument.Parse(body);
    }

    private static string? Val(XDocument d, string name) =>
        d.Descendants().FirstOrDefault(e => e.Name.LocalName == name)?.Value;

    private static string Describe(string? code, XDocument doc) =>
        code is not null && Reasons.TryGetValue(code, out var reason)
            ? reason
            : Val(doc, "Message") ?? "Biller refused the payment";
}
