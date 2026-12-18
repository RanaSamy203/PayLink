using System.Text;
using System.Text.Json;
using PayLink.Billers.Contracts;
using PayLink.Billers.Infrastructure;

namespace PayLink.Billers.ElectroCo;

/// <summary>v2: new field names, amounts in piasters, every request signed (HMAC-SHA256 in X-Signature).</summary>
internal sealed class ElectroCoV2Protocol : IElectroCoProtocol
{
    private readonly string _key;

    public ElectroCoV2Protocol(string signingKey)
    {
        if (string.IsNullOrWhiteSpace(signingKey))
            throw new InvalidOperationException("Billers:ElectroCo:SigningKey is required for API v2.");
        _key = signingKey;
    }

    public HttpRequestMessage BuildInquiry(string meterNumber) =>
        SignedPost("api/v2/inquiry", new { meter_no = meterNumber });

    public HttpRequestMessage BuildPay(BillerPaymentRequest r) =>
        SignedPost("api/v2/payments", new
        {
            request_id = r.PaymentReference,
            meter_no = r.AccountRef,
            amount_piasters = ToPiasters(r.Amount)
        });

    public HttpRequestMessage BuildStatus(string reference)
    {
        var path = $"api/v2/payments/{Uri.EscapeDataString(reference)}";
        var msg = new HttpRequestMessage(HttpMethod.Get, path);
        msg.Headers.Add("X-Signature", Hmac.Sha256Hex(_key, path));
        return msg;
    }

    public BillInquiryResult ParseInquiry(string body)
    {
        using var d = JsonDocument.Parse(body);
        var r = d.RootElement;
        if (!r.GetProperty("found").GetBoolean())
            return BillInquiryResult.Fail("NOT_FOUND", "Bill not found");
        return BillInquiryResult.Ok(r.GetProperty("amount_piasters").GetInt64() / 100m,
            JsonUtil.Str(r, "customer_name"), JsonUtil.Str(r, "bill_id"));
    }

    public BillerPaymentResult ParsePay(string body)
    {
        using var d = JsonDocument.Parse(body);
        var r = d.RootElement;
        var result = JsonUtil.Str(r, "result")?.ToLowerInvariant();
        return result switch
        {
            "paid" => BillerPaymentResult.Confirmed(JsonUtil.Str(r, "transaction_id")),
            "refused" => BillerPaymentResult.Refused(JsonUtil.Str(r, "error_code") ?? "REFUSED",
                JsonUtil.Str(r, "message") ?? "Biller refused the payment"),
            _ => BillerPaymentResult.Unknown($"Unexpected result '{result}'")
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
        msg.Headers.Add("X-Signature", Hmac.Sha256Hex(_key, json));
        return msg;
    }
}
