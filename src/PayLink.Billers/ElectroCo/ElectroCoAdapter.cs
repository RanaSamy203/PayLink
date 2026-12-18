using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PayLink.Billers.Contracts;
using PayLink.Billers.Infrastructure;

namespace PayLink.Billers.ElectroCo;

public sealed class ElectroCoAdapter : IBillerAdapter
{
    public const string Code = "ELECTROCO";

    private readonly HttpClient _http;
    private readonly IElectroCoProtocol _protocol;
    private readonly TimeSpan _timeout;
    private readonly ILogger<ElectroCoAdapter> _log;

    public ElectroCoAdapter(HttpClient http, IOptions<BillersOptions> options, ILogger<ElectroCoAdapter> log)
    {
        var o = options.Value;
        _http = http;
        _log = log;
        _timeout = TimeSpan.FromSeconds(o.TimeoutSeconds);
        _protocol = o.ElectroCo.ApiVersion switch
        {
            1 => new ElectroCoV1Protocol(),
            2 => new ElectroCoV2Protocol(o.ElectroCo.KeyId, o.ElectroCo.SigningKey),
            var v => throw new InvalidOperationException($"Unsupported ElectroCo API version {v}.")
        };
    }

    public string BillerCode => Code;
    public bool SupportsLiveInquiry => true;

    public Task<BillInquiryResult> InquireAsync(BillInquiryRequest request, CancellationToken ct = default) =>
        Guard.RunAsync(_timeout, ct, async t =>
        {
            using var msg = _protocol.BuildInquiry(request.AccountRef);
            using var resp = await _http.SendAsync(msg, t);
            var body = await resp.Content.ReadAsStringAsync(t);
            if ((int)resp.StatusCode >= 500) throw new HttpRequestException($"HTTP {(int)resp.StatusCode}");
            if (!resp.IsSuccessStatusCode)
                return BillInquiryResult.Fail($"HTTP_{(int)resp.StatusCode}", "Biller rejected the inquiry");
            return _protocol.ParseInquiry(body);
        }, reason => BillInquiryResult.Fail("BILLER_UNAVAILABLE", $"Biller unavailable ({reason})"),
        _log, "ElectroCo inquiry");

    public Task<BillerPaymentResult> PayAsync(BillerPaymentRequest request, CancellationToken ct = default) =>
        Guard.RunAsync(_timeout, ct, async t =>
        {
            using var msg = _protocol.BuildPay(request);
            using var resp = await _http.SendAsync(msg, t);
            var body = await resp.Content.ReadAsStringAsync(t);
            if ((int)resp.StatusCode >= 500) throw new HttpRequestException($"HTTP {(int)resp.StatusCode}");
            if (!resp.IsSuccessStatusCode)
                return BillerPaymentResult.Refused($"HTTP_{(int)resp.StatusCode}", "Biller rejected the payment");
            return _protocol.ParsePay(body);
        }, reason => BillerPaymentResult.Unknown($"ElectroCo did not answer in time ({reason})"),
        _log, "ElectroCo payment");

    public Task<BillerPaymentResult> QueryStatusAsync(string paymentReference, CancellationToken ct = default) =>
        Guard.RunAsync(_timeout, ct, async t =>
        {
            using var msg = _protocol.BuildStatus(paymentReference);
            using var resp = await _http.SendAsync(msg, t);
            var body = await resp.Content.ReadAsStringAsync(t);
            // "Not found" is NOT proof the biller never received it: stay Unknown, wait for reconciliation.
            if (!resp.IsSuccessStatusCode) return BillerPaymentResult.Unknown($"Status query HTTP {(int)resp.StatusCode}");
            return _protocol.ParsePay(body);
        }, reason => BillerPaymentResult.Unknown($"Status query failed ({reason})"),
        _log, "ElectroCo status");
}
