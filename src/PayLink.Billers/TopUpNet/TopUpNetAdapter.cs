using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PayLink.Billers.Contracts;
using PayLink.Billers.Infrastructure;

namespace PayLink.Billers.TopUpNet;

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

    public Task<BillerPaymentResult> PayAsync(BillerPaymentRequest request, CancellationToken ct = default) =>
        Guard.RunAsync(_timeout, ct, async t =>
        {
            var json = JsonSerializer.Serialize(new
            {
                paymentRef = request.PaymentReference,
                inquiryRef = "",
                mobileNumber = request.AccountRef,
                amountPiasters = ToPiasters(request.Amount),
                idempotencyRef = request.PaymentReference,
                callbackUrl = _opts.PublicCallbackUrl
            });
            using var msg = new HttpRequestMessage(HttpMethod.Post, "api/v2/payments")
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
            AddHeaders(msg, json);
            if (!string.IsNullOrWhiteSpace(_opts.PublicCallbackUrl))
                msg.Headers.Add("X-Callback-Url", _opts.PublicCallbackUrl);

            using var resp = await _http.SendAsync(msg, t);
            var body = await resp.Content.ReadAsStringAsync(t);
            if ((int)resp.StatusCode >= 500) throw new HttpRequestException($"HTTP {(int)resp.StatusCode}");
            if (!resp.IsSuccessStatusCode)
            {
                var err = TryParseError(body);
                return BillerPaymentResult.Refused(
                    err?.code ?? $"HTTP_{(int)resp.StatusCode}",
                    err?.message ?? "Biller rejected the top-up");
            }

            using var d = JsonDocument.Parse(body);
            var r = d.RootElement;
            var status = JsonUtil.Str(r, "status")?.ToLowerInvariant();
            var providerRef = JsonUtil.Str(r, "providerReference") ?? JsonUtil.Str(r, "transactionId");
            var message = JsonUtil.Str(r, "message");
            return status switch
            {
                "paid" or "success" => BillerPaymentResult.Confirmed(providerRef),
                "failed" => BillerPaymentResult.Refused(providerRef ?? "FAILED", message ?? "Top-up failed"),
                "accepted" or "pending" => BillerPaymentResult.Accepted(message ?? "Waiting for TopUpNet callback"),
                "rejected" => BillerPaymentResult.Refused(JsonUtil.Str(r, "errorCode") ?? "REJECTED", message ?? "Biller rejected the top-up"),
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

    private static (string? code, string? message)? TryParseError(string body)
    {
        try
        {
            using var d = JsonDocument.Parse(body);
            var r = d.RootElement;
            return (JsonUtil.Str(r, "code"), JsonUtil.Str(r, "message"));
        }
        catch { return null; }
    }

    private static long ToPiasters(decimal egp) =>
        (long)decimal.Round(egp * 100m, 0, MidpointRounding.AwayFromZero);

    private void AddHeaders(HttpRequestMessage msg, string payload)
    {
        if (!string.IsNullOrEmpty(_opts.KeyId))
            msg.Headers.Add("X-TopUpNet-KeyId", _opts.KeyId);
        msg.Headers.Add("X-TopUpNet-Signature", Hmac.Sha256Hex(_opts.SigningKey, payload));
    }
}
