using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml;
using Microsoft.Extensions.Logging;

namespace PayLink.Billers.Infrastructure;

internal static class Guard
{
    /// <summary>
    /// Runs a biller call with a timeout. Timeout, network and parsing problems mean "we do not know
    /// what the biller did", so they map to onUncertain (Unknown) and never to a refusal.
    /// </summary>
    public static async Task<T> RunAsync<T>(TimeSpan timeout, CancellationToken ct,
        Func<CancellationToken, Task<T>> action, Func<string, T> onUncertain, ILogger log, string op)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            return await action(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            log.LogWarning("{Op} timed out after {Seconds}s", op, timeout.TotalSeconds);
            return onUncertain("timeout");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or XmlException
                                      or KeyNotFoundException or FormatException or InvalidOperationException)
        {
            log.LogWarning(ex, "{Op} failed with an uncertain outcome", op);
            return onUncertain(ex is HttpRequestException ? "network error" : "unreadable response");
        }
    }
}

internal static class Hmac
{
    public static string Sha256Hex(string key, string data) =>
        Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(data)))
            .ToLowerInvariant();

    public static bool Verify(string key, string data, string? signature)
    {
        if (string.IsNullOrWhiteSpace(signature)) return false;
        var expected = Encoding.UTF8.GetBytes(Sha256Hex(key, data));
        var actual = Encoding.UTF8.GetBytes(signature.Trim().ToLowerInvariant());
        return CryptographicOperations.FixedTimeEquals(expected, actual);
    }
}

internal static class JsonUtil
{
    public static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
