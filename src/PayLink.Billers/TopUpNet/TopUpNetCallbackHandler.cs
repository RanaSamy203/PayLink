using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PayLink.Billers.Contracts;
using PayLink.Billers.Infrastructure;

namespace PayLink.Billers.TopUpNet;

public enum CallbackResult { Processed, DuplicateIgnored, InvalidSignature, Malformed }

/// <summary>
/// Called by the API controller (Part A) with the RAW request body and the X-Signature header.
/// Verifies the HMAC signature, ignores duplicates (logged), and passes the outcome to the payment core.
/// </summary>
public sealed class TopUpNetCallbackHandler
{
    private readonly IBillerOutcomeSink _sink;
    private readonly ICallbackDeduplicator _dedup;
    private readonly string _secret;
    private readonly ILogger<TopUpNetCallbackHandler> _log;

    public TopUpNetCallbackHandler(IBillerOutcomeSink sink, ICallbackDeduplicator dedup,
        IOptions<BillersOptions> options, ILogger<TopUpNetCallbackHandler> log)
    {
        _sink = sink;
        _dedup = dedup;
        _secret = string.IsNullOrEmpty(options.Value.TopUpNet.CallbackSecret) ? options.Value.TopUpNet.SigningKey : options.Value.TopUpNet.CallbackSecret;
        _log = log;
    }

    public async Task<CallbackResult> HandleAsync(string rawBody, string? signature, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(_secret) || !Hmac.Verify(_secret, rawBody, signature))
        {
            _log.LogWarning("TopUpNet callback rejected: invalid or missing signature");
            return CallbackResult.InvalidSignature;
        }

        string? reference, error, message;
        BillerPaymentStatus? status;
        try
        {
            using var d = JsonDocument.Parse(rawBody);
            var r = d.RootElement;
            reference = JsonUtil.Str(r, "reference");
            error = JsonUtil.Str(r, "errorCode");
            message = JsonUtil.Str(r, "message");
            status = JsonUtil.Str(r, "status")?.ToLowerInvariant() switch
            {
                "success" => BillerPaymentStatus.Confirmed,
                "failed" => BillerPaymentStatus.Refused,
                _ => null
            };
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return CallbackResult.Malformed;
        }

        if (string.IsNullOrWhiteSpace(reference) || status is null) return CallbackResult.Malformed;

        var key = $"topupnet:{reference}";
        if (!_dedup.TryMarkProcessed(key))
        {
            _log.LogWarning("Duplicate TopUpNet callback ignored for payment {Reference}", reference);
            return CallbackResult.DuplicateIgnored;
        }

        try
        {
            await _sink.OnBillerOutcomeAsync(reference, status.Value, error, message, ct);
        }
        catch
        {
            _dedup.Release(key); // let TopUpNet's retry succeed
            throw;
        }

        return CallbackResult.Processed;
    }
}
