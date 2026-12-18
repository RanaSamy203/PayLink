using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using PayLink.Billers.Contracts;
using PayLink.Billers.TopUpNet;

namespace PayLink.Billers.NetCo;

public sealed record BatchResultSummary(int Processed, int DuplicatesIgnored, int Skipped);

/// <summary>Builds the daily upload CSV and applies the next-morning result CSV. A scheduler (daily job) calls these.</summary>
public sealed class NetCoBatchProcessor
{
    private readonly INetCoBatchQueue _queue;
    private readonly IBillerOutcomeSink _sink;
    private readonly ICallbackDeduplicator _dedup;
    private readonly ILogger<NetCoBatchProcessor> _log;

    public NetCoBatchProcessor(INetCoBatchQueue queue, IBillerOutcomeSink sink,
        ICallbackDeduplicator dedup, ILogger<NetCoBatchProcessor> log)
    {
        _queue = queue; _sink = sink; _dedup = dedup; _log = log;
    }

    /// <summary>Header: reference,account,amount  (amount in EGP, 2 decimals, invariant culture).</summary>
    public string BuildBatchCsv()
    {
        var sb = new StringBuilder("reference,account,amount\n");
        foreach (var p in _queue.DrainAll())
            sb.Append(Csv(p.PaymentReference)).Append(',').Append(Csv(p.AccountRef)).Append(',')
              .Append(p.Amount.ToString("F2", CultureInfo.InvariantCulture)).Append('\n');
        return sb.ToString();
    }

    /// <summary>Result file header: reference,status,errorCode,message  (status = success | failed).</summary>
    public async Task<BatchResultSummary> ApplyResultFileAsync(string csv, CancellationToken ct = default)
    {
        int processed = 0, dup = 0, skipped = 0;
        foreach (var line in csv.Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1))
        {
            var c = line.TrimEnd('\r').Split(',');
            var status = c.Length > 1 ? c[1].Trim().ToLowerInvariant() : "";
            if (c.Length < 2 || string.IsNullOrWhiteSpace(c[0]) || (status != "success" && status != "failed"))
            {
                skipped++;
                _log.LogWarning("Skipped malformed NetCo result line: {Line}", line);
                continue;
            }

            var key = $"netco:{c[0].Trim()}";
            if (!_dedup.TryMarkProcessed(key)) { dup++; continue; }
            try
            {
                await _sink.OnBillerOutcomeAsync(c[0].Trim(),
                    status == "success" ? BillerPaymentStatus.Confirmed : BillerPaymentStatus.Refused,
                    c.Length > 2 ? c[2].Trim() : null, c.Length > 3 ? c[3].Trim() : null, ct);
                processed++;
            }
            catch { _dedup.Release(key); throw; }
        }
        return new BatchResultSummary(processed, dup, skipped);
    }

    private static string Csv(string v) => v.Contains(',') || v.Contains('"') || v.Contains('\n')
        ? $"\"{v.Replace("\"", "\"\"")}\"" : v;
}
