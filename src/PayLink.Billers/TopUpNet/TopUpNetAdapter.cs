using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PayLink.Billers.Contracts;
using PayLink.Billers.Infrastructure;

namespace PayLink.Billers.TopUpNet;

/// <summary>Async biller: replies "accepted" first, then calls our callback with success or failed.</summary>
public sealed class TopUpNetAdapter : IBillerAdapter
{
    public const string Code = "TOPUPNET";

    private readonly HttpClient _http;
    private readonly TopUpNetOptions _opts;
    private readonly TimeSpan _timeout;
    private readonly ILogger<TopUpNetAdapter> _log;

    public TopUpNetAdapter(HttpClient http, IOptions<BillersOptions> options, ILogger<TopUpNetAdapter> log)
    {
        _http = http;
        _log = log;
        _opts = options.Value.TopUpNet;
        _timeout = TimeSpan.FromSeconds(options.Value.TimeoutSeconds);
    }

    public string BillerCode => Code;
    public bool SupportsLiveInquiry => false;

    public Task<BillInquiryResult> InquireAsync(BillInquiryRequest request, CancellationToken ct = default) =>
        Task.FromResult(BillInquiryResult.Fail("INQUIRY_NOT_SUPPORTED",
            "Mobile top-up has no bill inquiry; use the amount entered by the customer."));

    // NOTE: field names are assumptions - align them with the instructors' mock contract.
    public Task<BillerPaymentResult> PayAsync(BillerPaymentRequest request, CancellationToken ct = default) =>
        Guard.RunAsync(_timeout, ct, async t =>
        {
            var json = JsonSerializer.Serialize(new
            {
                reference = request.PaymentReference,
                phone = request.AccountRef,
                amount = request.Amount,
                callbackUrl = _opts.PublicCallbackUrl
            });
            using var msg = new HttpRequestMessage(HttpMethod.Post, "api/topups")
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
            using var resp = await _http.SendAsync(msg, t);
            var body = await resp.Content.ReadAsStringAsync(t);
            if ((int)resp.StatusCode >= 500) throw new HttpRequestException($"HTTP {(int)resp.StatusCode}");
            if (!resp.IsSuccessStatusCode)
                return BillerPaymentResult.Refused($"HTTP_{(int)resp.StatusCode}", "Biller rejected the top-up");

            using var d = JsonDocument.Parse(body);
            var r = d.RootElement;
            return JsonUtil.Str(r, "status")?.ToLowerInvariant() switch
            {
                "accepted" => BillerPaymentResult.Accepted("Waiting for TopUpNet callback"),
                "rejected" => BillerPaymentResult.Refused(JsonUtil.Str(r, "errorCode") ?? "REJECTED",
                    JsonUtil.Str(r, "message") ?? "Biller rejected the top-up"),
                _ => BillerPaymentResult.Unknown("Unexpected TopUpNet answer")
            };
        }, reason => BillerPaymentResult.Unknown($"TopUpNet did not answer in time ({reason})"),
        _log, "TopUpNet payment");

    public Task<BillerPaymentResult> QueryStatusAsync(string paymentReference, CancellationToken ct = default) =>
        Guard.RunAsync(_timeout, ct, async t =>
        {
            using var msg = new HttpRequestMessage(HttpMethod.Get, $"api/topups/{Uri.EscapeDataString(paymentReference)}");
            using var resp = await _http.SendAsync(msg, t);
            var body = await resp.Content.ReadAsStringAsync(t);
            if (!resp.IsSuccessStatusCode) return BillerPaymentResult.Unknown($"Status query HTTP {(int)resp.StatusCode}");

            using var d = JsonDocument.Parse(body);
            var r = d.RootElement;
            return JsonUtil.Str(r, "status")?.ToLowerInvariant() switch
            {
                "success" => BillerPaymentResult.Confirmed(JsonUtil.Str(r, "transactionId")),
                "failed" => BillerPaymentResult.Refused(JsonUtil.Str(r, "errorCode") ?? "FAILED",
                    JsonUtil.Str(r, "message") ?? "Top-up failed"),
                "pending" or "accepted" => BillerPaymentResult.Accepted("Still pending at TopUpNet"),
                _ => BillerPaymentResult.Unknown("Unexpected TopUpNet status")
            };
        }, reason => BillerPaymentResult.Unknown($"Status query failed ({reason})"),
        _log, "TopUpNet status");
}
