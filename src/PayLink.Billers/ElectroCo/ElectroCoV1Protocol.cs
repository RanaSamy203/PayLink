using System.Text;
using System.Text.Json;
using PayLink.Billers.Contracts;
using PayLink.Billers.Infrastructure;

namespace PayLink.Billers.ElectroCo;

// NOTE: field names are assumptions - align them with the instructors' mock contract.
internal sealed class ElectroCoV1Protocol : IElectroCoProtocol
{
    public HttpRequestMessage BuildInquiry(string meterNumber) =>
        Post("api/v1/inquiry", new { meterNumber });

    public HttpRequestMessage BuildPay(BillerPaymentRequest r) =>
        Post("api/v1/payments", new { reference = r.PaymentReference, meterNumber = r.AccountRef, amount = r.Amount });

    public HttpRequestMessage BuildStatus(string reference) =>
        new(HttpMethod.Get, $"api/v1/payments/{Uri.EscapeDataString(reference)}");

    public BillInquiryResult ParseInquiry(string body)
    {
        using var d = JsonDocument.Parse(body);
        var r = d.RootElement;
        if (!r.GetProperty("found").GetBoolean())
            return BillInquiryResult.Fail("NOT_FOUND", "Bill not found");
        return BillInquiryResult.Ok(r.GetProperty("amount").GetDecimal(),
            JsonUtil.Str(r, "customerName"), JsonUtil.Str(r, "billId"));
    }

    public BillerPaymentResult ParsePay(string body)
    {
        using var d = JsonDocument.Parse(body);
        var r = d.RootElement;
        var status = JsonUtil.Str(r, "status")?.ToLowerInvariant();
        return status switch
        {
            "paid" => BillerPaymentResult.Confirmed(JsonUtil.Str(r, "transactionId")),
            "refused" => BillerPaymentResult.Refused(JsonUtil.Str(r, "errorCode") ?? "REFUSED",
                JsonUtil.Str(r, "message") ?? "Biller refused the payment"),
            _ => BillerPaymentResult.Unknown($"Unexpected status '{status}'")
        };
    }

    private static HttpRequestMessage Post(string path, object body) =>
        new(HttpMethod.Post, path)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
        };
}
