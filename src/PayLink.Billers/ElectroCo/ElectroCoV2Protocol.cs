using System.Text;
using System.Text.Json;
using PayLink.Billers.Contracts;
using PayLink.Billers.Infrastructure;

namespace PayLink.Billers.ElectroCo;

internal sealed class ElectroCoV2Protocol : IElectroCoProtocol
{
    private readonly string _keyId;
    private readonly string _key;

    public ElectroCoV2Protocol(string keyId, string signingKey)
    {
        if (string.IsNullOrWhiteSpace(keyId))
            throw new InvalidOperationException("Billers:ElectroCo:KeyId is required for API v2.");
        if (string.IsNullOrWhiteSpace(signingKey))
            throw new InvalidOperationException("Billers:ElectroCo:SigningKey is required for API v2.");
        _keyId = keyId;
        _key = signingKey;
    }

    public HttpRequestMessage BuildInquiry(string meterNumber) =>
        SignedPost("api/v2/inquiries", new { meterRef = meterNumber });

    public HttpRequestMessage BuildPay(BillerPaymentRequest r) =>
        SignedPost("api/v2/payments", new
        {
            paymentRef = r.PaymentReference,
            meterRef = r.AccountRef,
            amountPiasters = ToPiasters(r.Amount)
        });

    public HttpRequestMessage BuildStatus(string reference)
    {
        var path = $"api/v2/payments/{Uri.EscapeDataString(reference)}";
        var msg = new HttpRequestMessage(HttpMethod.Get, path);
        AddHeaders(msg, path);
        return msg;
    }

    public BillInquiryResult ParseInquiry(string body)
    {
        using var d = JsonDocument.Parse(body);
        var r = d.RootElement;
        if (r.TryGetProperty("found", out var found) && !found.GetBoolean())
            return BillInquiryResult.Fail("NOT_FOUND", "Bill not found");

        long piasters = 0;
        if (r.TryGetProperty("outstandingPiasters", out var op)) piasters = op.GetInt64();
        else if (r.TryGetProperty("amountPiasters", out var ap)) piasters = ap.GetInt64();

        return BillInquiryResult.Ok(piasters / 100m,
            JsonUtil.Str(r, "customerName"),
            JsonUtil.Str(r, "inquiryRef") ?? JsonUtil.Str(r, "bill_id"));
    }

    public BillerPaymentResult ParsePay(string body)
    {
        using var d = JsonDocument.Parse(body);
        var r = d.RootElement;
        var status = JsonUtil.Str(r, "status")?.ToLowerInvariant();
        return status switch
        {
            "paid" => BillerPaymentResult.Confirmed(JsonUtil.Str(r, "transactionId")),
            "failed" => BillerPaymentResult.Refused(JsonUtil.Str(r, "transactionId") ?? "DECLINED",
                JsonUtil.Str(r, "message") ?? "Biller declined"),
            _ => BillerPaymentResult.Unknown($"Unexpected status '{status}'")
        };
    }

    private static long ToPiasters(decimal egp) =>
        (long)decimal.Round(egp * 100m, 0, MidpointRounding.AwayFromZero);

    private HttpRequestMessage SignedPost(string path, object body)
    {
        var json = JsonSerializer.Serialize(body);
        var msg = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        AddHeaders(msg, json);
        return msg;
    }

    private void AddHeaders(HttpRequestMessage msg, string payload)
    {
        msg.Headers.Add("X-ElectroCo-KeyId", _keyId);
        msg.Headers.Add("X-ElectroCo-Signature", Hmac.Sha256Hex(_key, payload));
    }
}
