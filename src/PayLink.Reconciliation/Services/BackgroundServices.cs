using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using PayLink.Contracts;
using PayLink.Reconciliation.Domain;

namespace PayLink.Reconciliation.Services;

public sealed class ReconciliationOptions
{
    /// <summary>Folder where billers drop their settlement files, named BILLERCODE_yyyy-MM-dd.csv.</summary>
    public string SettlementFolder { get; set; } = "/data/settlements";

    /// <summary>Hour (Cairo time) when the nightly run starts.</summary>
    public int RunAtHourCairo { get; set; } = 2;
}

/// <summary>Observer: copies every payment event into Reconciliation's own payment table.</summary>
public sealed class PaymentProjectionSubscriber(IEventBus bus, IServiceScopeFactory scopes) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await bus.SubscribeAsync<PaymentCompletedEvent>(PaymentProjectionService.Consumer, (e, ct) =>
            ApplyAsync(e.EventId, e.OccurredAt, e.Reference, e.BillerCode, e.Amount, SnapshotStatus.Completed, ct), stoppingToken);

        await bus.SubscribeAsync<PaymentFailedEvent>(PaymentProjectionService.Consumer, (e, ct) =>
            ApplyAsync(e.EventId, e.OccurredAt, e.Reference, e.BillerCode, e.Amount, SnapshotStatus.Failed, ct), stoppingToken);

        await bus.SubscribeAsync<PaymentUnknownEvent>(PaymentProjectionService.Consumer, (e, ct) =>
            ApplyAsync(e.EventId, e.OccurredAt, e.Reference, e.BillerCode, e.Amount, SnapshotStatus.Unknown, ct), stoppingToken);
    }

    private async Task ApplyAsync(Guid eventId, DateTime occurredAt, string reference, string billerCode, decimal amount, SnapshotStatus status, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<PaymentProjectionService>();
        await service.ApplyAsync(eventId, occurredAt, reference, billerCode, amount, status, ct);
    }
}

/// <summary>Reads the settlement files in the folder and reconciles every file that was not reconciled yet.</summary>
public sealed class SettlementFolderScanner(IServiceScopeFactory scopes, IOptions<ReconciliationOptions> options, ILogger<SettlementFolderScanner> logger)
{
    private static readonly Regex NamePattern = new(@"^(?<biller>[A-Za-z0-9_]+?)_(?<date>\d{4}-\d{2}-\d{2})\.csv$", RegexOptions.Compiled);

    public async Task<int> ScanAsync(CancellationToken ct = default)
    {
        var folder = options.Value.SettlementFolder;
        if (!Directory.Exists(folder))
        {
            logger.LogWarning("The settlement folder {Folder} does not exist", folder);
            return 0;
        }

        var processed = 0;
        foreach (var path in Directory.EnumerateFiles(folder, "*.csv").Order())
        {
            var fileName = Path.GetFileName(path);
            var match = NamePattern.Match(fileName);
            if (!match.Success || !DateOnly.TryParseExact(match.Groups["date"].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                logger.LogWarning("Skipped {File}: the name must be BILLERCODE_yyyy-MM-dd.csv", fileName);
                continue;
            }

            using var scope = scopes.CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<ReconciliationService>();
            try
            {
                await service.ProcessAsync(match.Groups["biller"].Value, date, fileName, await File.ReadAllTextAsync(path, ct), ct);
                processed++;
            }
            catch (ReconciliationException ex) when (ex.Kind == ReconciliationErrorKind.Conflict)
            {
                // Already reconciled earlier: nothing to do.
            }
        }

        return processed;
    }
}

/// <summary>Runs the scanner every night at the configured hour (Cairo time).</summary>
public sealed class NightlyReconciliationService(SettlementFolderScanner scanner, IOptions<ReconciliationOptions> options, TimeProvider clock, ILogger<NightlyReconciliationService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(DelayUntilNextRun(), stoppingToken);
                var count = await scanner.ScanAsync(stoppingToken);
                logger.LogInformation("Nightly reconciliation finished: {Count} files processed", count);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "The nightly reconciliation failed; it will run again tomorrow");
            }
        }
    }

    private TimeSpan DelayUntilNextRun()
    {
        var now = CairoTime.Now(clock);
        var next = new DateTimeOffset(now.Year, now.Month, now.Day, options.Value.RunAtHourCairo, 0, 0, now.Offset);
        if (next <= now)
        {
            next = next.AddDays(1);
        }

        return next - now;
    }
}
