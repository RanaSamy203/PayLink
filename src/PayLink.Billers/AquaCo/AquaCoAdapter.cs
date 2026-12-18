using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PayLink.Billers.Contracts;
using PayLink.Billers.Infrastructure;

namespace PayLink.Billers.AquaCo;

public sealed class AquaCoAdapter : IBillerAdapter
{
    public const string Code = "AQUACO";

    private readonly HttpClient _http;
    private readonly string _keyId;
    private readonly string _key;
    private readonly TimeSpan _timeout;
    private readonly ILogger<AquaCoAdapter> _log;

    public AquaCoAdapter(HttpClient http, IOptions<BillersOptions> options, ILogger<AquaCoAdapter> log)
    {
        var o = options.Value;
        _http = http;
        _log = log;
        _timeout = TimeSpan.FromSeconds(o.TimeoutSeconds);
        _keyId = o.AquaCo.KeyId;
        _key = o.AquaCo.SigningKey;
    }

    public string BillerCode => Code;
    public bool SupportsLiveInquiry => true;

    public Task<BillInquiryResult> InquireAsync(BillInquiryRequest request, CancellationToken ct = default) =>
        Guard.RunAsync(_timeout, ct, async t =>
        {
            var json = JsonSerializer.Serialize(new { accountRef = request.AccountRef });
            using var msg = SignedPost("api/v2/inquiries", json);
            using var resp = await _http.SendAsync(msg, t);
            var body = await resp.Content.ReadAsStringAsync(t);
            if ((int)resp.StatusCode >= 500) throw new HttpRequestException($"HTTP {(int)resp.StatusCode}");
            if (!resp.IsSuccessStatusCode)
            {
                var err = TryParseError(body);
                return BillInquiryResult.Fail(
                    err?.code ?? $"HTTP_{(int)resp.StatusCode}",
                    err?.message ?? "Biller rejected the inquiry");
            }
            return ParseInquiry(body);
        }, reason => BillInquiryResult.Fail("BILLER_UNAVAILABLE", $"Biller unavailable ({reason})"),
        _log, "AquaCo inquiry");

    public Task<BillerPaymentResult> PayAsync(BillerPaymentRequest request, CancellationToken ct = default) =>
        Guard.RunAsync(_timeout, ct, async t =>
        {
            var json = JsonSerializer.Serialize(new
            {
                paymentRef = request.PaymentReference,
                inquiryRef = "",
                accountRef = request.AccountRef,
                amountPiasters = ToPiasters(request.Amount),
                idempotencyRef = request.PaymentReference
            });
            using var msg = SignedPost("api/v2/payments", json);
            using var resp = await _http.SendAsync(msg, t);
            var body = await resp.Content.ReadAsStringAsync(t);
            if ((int)resp.StatusCode >= 500) throw new HttpRequestException($"HTTP {(int)resp.StatusCode}");
            if (!resp.IsSuccessStatusCode)
            {
                var err = TryParseError(body);
                return BillerPaymentResult.Refused(
                    err?.code ?? $"HTTP_{(int)resp.StatusCode}",
                    err?.message ?? "Biller rejected the payment");
            }
            return ParsePay(body);
        }, reason => BillerPaymentResult.Unknown($"AquaCo did not answer in time ({reason})"),
        _log, "AquaCo payment");

    public Task<BillerPaymentResult> QueryStatusAsync(string paymentReference, CancellationToken ct = default) =>
        Guard.RunAsync(_timeout, ct, async t =>
        {
            var path = $"api/v2/payments/{Uri.EscapeDataString(paymentReference)}";
            using var msg = SignedGet(path);
            using var resp = await _http.SendAsync(msg, t);
            var body = await resp.Content.ReadAsStringAsync(t);
            if (!resp.IsSuccessStatusCode) return BillerPaymentResult.Unknown($"Status query HTTP {(int)resp.StatusCode}");
            return ParsePay(body);
        }, reason => BillerPaymentResult.Unknown($"Status query failed ({reason})"),
        _log, "AquaCo status");

    private static BillInquiryResult ParseInquiry(string body)
    {
        using var d = JsonDocument.Parse(body);
        var r = d.RootElement;
        long piasters = 0;
        if (r.TryGetProperty("outstandingPiasters", out var op)) piasters = op.GetInt64();
        else if (r.TryGetProperty("amountPiasters", out var ap)) piasters = ap.GetInt64();
        var customer = JsonUtil.Str(r, "customerLabel") ?? JsonUtil.Str(r, "customerName");
        var billRef = JsonUtil.Str(r, "inquiryRef") ?? JsonUtil.Str(r, "billId");
        return BillInquiryResult.Ok(piasters / 100m, customer, billRef);
    }

    private static BillerPaymentResult ParsePay(string body)
    {
        using var d = JsonDocument.Parse(body);
        var r = d.RootElement;
        var status = JsonUtil.Str(r, "status")?.ToLowerInvariant();
        var providerRef = JsonUtil.Str(r, "providerReference") ?? JsonUtil.Str(r, "transactionId");
        var message = JsonUtil.Str(r, "message");
        return status switch
        {
            "paid" => BillerPaymentResult.Confirmed(providerRef),
            "failed" => BillerPaymentResult.Refused(providerRef ?? "REFUSED", message ?? "Biller refused the payment"),
            "accepted" => BillerPaymentResult.Accepted(message),
            "rejected" => BillerPaymentResult.Refused(JsonUtil.Str(r, "errorCode") ?? "REJECTED", message ?? "Biller rejected"),
            _ => BillerPaymentResult.Unknown($"Unexpected status '{status}'")
        };
    }

    private static (string? code, string? message)? TryParseError(string body)
    {
        try
        {
            using var d = JsonDocument.Parse(body);
            var r = d.RootElement;
            return (JsonUtil.Str(r, "code"), JsonUtil.Str(r, "message"));
        }
        catch
        {
            return null;
        }
    }

    private static long ToPiasters(decimal egp) =>
        (long)decimal.Round(egp * 100m, 0, MidpointRounding.AwayFromZero);

    private HttpRequestMessage SignedPost(string path, string json)
    {
        var msg = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        AddHeaders(msg, json);
        return msg;
    }

    private HttpRequestMessage SignedGet(string path)
    {
        var msg = new HttpRequestMessage(HttpMethod.Get, path);
        AddHeaders(msg, path);
        return msg;
    }

    private void AddHeaders(HttpRequestMessage msg, string payload)
    {
        if (!string.IsNullOrEmpty(_keyId))
            msg.Headers.Add("X-AquaCo-KeyId", _keyId);
        msg.Headers.Add("X-AquaCo-Signature", Hmac.Sha256Hex(_key, payload));
    }
}
