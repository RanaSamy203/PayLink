using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using PayLink.Billers;
using PayLink.Billers.Contracts;

namespace PayLink.Billers.Tests;

internal sealed class StubHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _fn;
    public StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> fn) => _fn = fn;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
        _fn(request, ct);
}

internal sealed class RecordingSink : IBillerOutcomeSink
{
    public List<(string Ref, BillerPaymentStatus Status, string? Error)> Calls { get; } = new();

    public Task OnBillerOutcomeAsync(string paymentReference, BillerPaymentStatus status,
        string? errorCode, string? message, CancellationToken ct = default)
    {
        Calls.Add((paymentReference, status, errorCode));
        return Task.CompletedTask;
    }
}

internal static class T
{
    public static IOptions<BillersOptions> Opts(Action<BillersOptions>? tweak = null)
    {
        var o = new BillersOptions();
        o.ElectroCo.KeyId = "electro-key-id";
        o.ElectroCo.SigningKey = "electro-key";
        o.AquaCo.KeyId = "aqua-key-id";
        o.AquaCo.SigningKey = "aqua-key";
        o.TopUpNet.KeyId = "topup-key-id";
        o.TopUpNet.SigningKey = "topup-key";
        o.TopUpNet.CallbackSecret = "topup-secret";
        tweak?.Invoke(o);
        return Options.Create(o);
    }

    public static HttpClient Client(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> fn) =>
        new(new StubHandler(fn)) { BaseAddress = new Uri("http://biller.test/"), Timeout = Timeout.InfiniteTimeSpan };

    public static HttpClient Client(Func<HttpRequestMessage, HttpResponseMessage> fn) =>
        Client((r, _) => Task.FromResult(fn(r)));

    public static HttpResponseMessage Json(string json, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    public static HttpResponseMessage Xml(string xml) =>
        new(HttpStatusCode.OK) { Content = new StringContent(xml, Encoding.UTF8, "text/xml") };

    public static string Sign(string key, string data) =>
        Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(data)))
            .ToLowerInvariant();
}
