using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PayLink.Contracts;
using PayLink.Reconciliation.Domain;
using PayLink.Reconciliation.Persistence;

namespace PayLink.Reconciliation.Services;

public enum ReconciliationErrorKind
{
    Validation,
    NotFound,
    Conflict,
}

public sealed class ReconciliationException(ReconciliationErrorKind kind, string message) : Exception(message)
{
    public ReconciliationErrorKind Kind { get; } = kind;
}

public sealed record ReportSummary(
    Guid ReportId,
    string BillerCode,
    DateOnly SettlementDate,
    ReportStatus Status,
    int Matched,
    int Differences,
    int ResolvedUnknown,
    string? Error);

/// <summary>
/// Nightly reconciliation of one biller and day (FR-26): reads the settlement file, compares it with PayLink's payments,
/// writes the report, resolves Unknown payments and publishes PaymentReconciledEvent for each of them.
/// </summary>
public sealed class ReconciliationService(ReconciliationDbContext db, IEventBus bus, TimeProvider clock, ILogger<ReconciliationService> logger)
{
    public async Task<ReportSummary> ProcessAsync(string billerCode, DateOnly settlementDate, string fileName, string? csv, CancellationToken ct = default)
    {
        var code = (billerCode ?? string.Empty).Trim().ToUpperInvariant();
        if (code.Length == 0)
        {
            throw new ReconciliationException(ReconciliationErrorKind.Validation, "The biller code is required.");
        }

        var existing = await db.SettlementFiles
            .Include(f => f.Report)
            .FirstOrDefaultAsync(f => f.BillerCode == code && f.SettlementDate == settlementDate, ct);

        if (existing is not null)
        {
            if (existing.Report?.Status == ReportStatus.Complete)
            {
                throw new ReconciliationException(ReconciliationErrorKind.Conflict, $"{code} {Day(settlementDate)} was already reconciled.");
            }

            // The earlier attempt was incomplete (bad file): remove it and run again (US-26 allows a rerun).
            db.SettlementFiles.Remove(existing);
            await db.SaveChangesAsync(ct);
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var file = new SettlementFile
        {
            Id = Guid.NewGuid(),
            BillerCode = code,
            SettlementDate = settlementDate,
            FileName = string.IsNullOrWhiteSpace(fileName) ? $"{code}_{Day(settlementDate)}.csv" : fileName,
            ReceivedAt = now,
        };
        var report = new ReconciliationReport
        {
            Id = Guid.NewGuid(),
            ReportDate = settlementDate,
            CreatedAt = now,
        };
        file.Report = report;

        var parsed = SettlementCsvParser.Parse(csv);
        if (parsed.Errors.Count > 0)
        {
            // Incomplete: no payment is changed (US-26 exceptional scenario).
            report.Status = ReportStatus.Incomplete;
            report.ErrorMessage = Truncate(string.Join(" ", parsed.Errors), 500);
            db.SettlementFiles.Add(file);
            await db.SaveChangesAsync(ct);
            logger.LogWarning("Reconciliation of {Biller} {Date} is incomplete: {Error}", code, settlementDate, report.ErrorMessage);
            return Summary(file, report, 0);
        }

        file.Records = parsed.Entries.Select(e => new SettlementRecord
        {
            Id = Guid.NewGuid(),
            PaymentReference = e.Reference,
            Amount = e.Amount,
            BillerStatus = e.Status,
            TransactionDate = e.TransactionDate,
        }).ToList();

        var references = parsed.Entries.Select(e => e.Reference).ToList();
        var snapshots = await db.PaymentSnapshots
            .Where(p => p.BillerCode == code && (p.PaymentDate == settlementDate || references.Contains(p.Reference)))
            .ToListAsync(ct);

        var result = ReconciliationEngine.Compare(
            snapshots.Select(p => new PaymentView(p.Reference, p.Amount, p.Status)),
            parsed.Entries);

        report.Status = ReportStatus.Complete;
        report.MatchedCount = result.Matched;
        report.DifferenceCount = result.Differences.Count;
        report.Differences = result.Differences.Select(d => new ReconciliationDifference
        {
            Id = Guid.NewGuid(),
            PaymentReference = d.Reference,
            Type = d.Type,
            Details = Truncate(d.Details, 500),
        }).ToList();

        foreach (var resolution in result.Resolutions)
        {
            var snapshot = snapshots.First(s => s.Reference == resolution.Reference);
            snapshot.Status = resolution.ResolvedStatus;
            snapshot.LastEventAt = now;
        }

        db.SettlementFiles.Add(file);
        await db.SaveChangesAsync(ct);

        // Publish after the changes are saved, so nobody hears about a result that was not stored.
        foreach (var resolution in result.Resolutions)
        {
            try
            {
                await bus.PublishAsync(new PaymentReconciledEvent(Guid.NewGuid(), now, resolution.Reference, resolution.ResolvedStatus.ToString(), report.Id), ct);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Could not publish PaymentReconciledEvent for {Reference}", resolution.Reference);
            }
        }

        logger.LogInformation("Reconciled {Biller} {Date}: {Matched} matched, {Differences} differences, {Resolved} unknown payments resolved", code, settlementDate, result.Matched, result.Differences.Count, result.Resolutions.Count);
        return Summary(file, report, result.Resolutions.Count);
    }

    /// <summary>A support employee marks a difference as reviewed. The action goes to the audit log through an event.</summary>
    public async Task MarkDifferenceResolvedAsync(Guid differenceId, string reason, Guid actorId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new ReconciliationException(ReconciliationErrorKind.Validation, "A reason is required (it is written to the audit log).");
        }

        var difference = await db.Differences.FirstOrDefaultAsync(d => d.Id == differenceId, ct)
            ?? throw new ReconciliationException(ReconciliationErrorKind.NotFound, $"Difference {differenceId} was not found.");

        if (difference.Resolved)
        {
            return;
        }

        difference.Resolved = true;
        await db.SaveChangesAsync(ct);

        try
        {
            await bus.PublishAsync(new AdminActionPerformedEvent(
                Guid.NewGuid(),
                clock.GetUtcNow().UtcDateTime,
                actorId,
                "RECONCILIATION_DIFFERENCE_RESOLVED",
                "reconciliation_difference",
                difference.Id,
                $"type={difference.Type}; reference={difference.PaymentReference}",
                reason), ct);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not publish the audit event for difference {Id}", difference.Id);
        }
    }

    private static ReportSummary Summary(SettlementFile file, ReconciliationReport report, int resolved) =>
        new(report.Id, file.BillerCode, file.SettlementDate, report.Status, report.MatchedCount, report.DifferenceCount, resolved, report.ErrorMessage);

    private static string Day(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..max];
}
