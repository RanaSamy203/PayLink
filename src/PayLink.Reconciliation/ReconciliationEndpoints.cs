using Microsoft.EntityFrameworkCore;
using PayLink.Reconciliation.Domain;
using PayLink.Reconciliation.Persistence;
using PayLink.Reconciliation.Services;

namespace PayLink.Reconciliation;

public sealed record ReportListItem(Guid Id, string BillerCode, DateOnly SettlementDate, ReportStatus Status, int Matched, int Differences, string? Error, DateTime CreatedAt);

public sealed record DifferenceDto(Guid Id, string? PaymentReference, DifferenceType Type, string Details, bool Resolved);

public sealed record ReportDetails(ReportListItem Report, IReadOnlyList<DifferenceDto> Differences);

public sealed record ResolveRequest(string Reason);

public static class ReconciliationEndpoints
{
    public static IEndpointRouteBuilder MapReconciliationEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/reconciliation").WithTags("Reconciliation");

        // The latest reports (support, FR-26).
        group.MapGet("/reports", async (ReconciliationDbContext db, CancellationToken ct) =>
        {
            var rows = await (from report in db.Reports.AsNoTracking()
                              join file in db.SettlementFiles.AsNoTracking() on report.SettlementFileId equals file.Id
                              orderby report.CreatedAt descending
                              select new { report, file.BillerCode }).Take(50).ToListAsync(ct);
            return Results.Ok(rows.Select(r => ToItem(r.report, r.BillerCode)).ToList());
        });

        // One report with its differences.
        group.MapGet("/reports/{reportId:guid}", async (Guid reportId, ReconciliationDbContext db, CancellationToken ct) =>
        {
            var report = await db.Reports.AsNoTracking().Include(r => r.Differences).FirstOrDefaultAsync(r => r.Id == reportId, ct);
            if (report is null)
            {
                return Results.NotFound(new { error = "The report was not found." });
            }

            var billerCode = await db.SettlementFiles.AsNoTracking().Where(f => f.Id == report.SettlementFileId).Select(f => f.BillerCode).FirstAsync(ct);
            var differences = report.Differences
                .Select(d => new DifferenceDto(d.Id, d.PaymentReference, d.Type, d.Details, d.Resolved))
                .ToList();
            return Results.Ok(new ReportDetails(ToItem(report, billerCode), differences));
        });

        // Upload a settlement file by hand: the body is the CSV text.
        group.MapPost("/settlements/{billerCode}/{date}", async (string billerCode, DateOnly date, HttpRequest request, ReconciliationService service, CancellationToken ct) =>
        {
            using var reader = new StreamReader(request.Body);
            var csv = await reader.ReadToEndAsync(ct);
            return await RunAsync(async () => Results.Ok(await service.ProcessAsync(billerCode, date, string.Empty, csv, ct)));
        });

        // Run the folder scan now instead of waiting for the night.
        group.MapPost("/run", async (SettlementFolderScanner scanner, CancellationToken ct) =>
            Results.Ok(new { processedFiles = await scanner.ScanAsync(ct) }));

        // A support employee marks a difference as reviewed. The actor comes from the X-Actor-Id header until Accounts adds authentication.
        group.MapPut("/differences/{differenceId:guid}/resolve", (Guid differenceId, ResolveRequest request, HttpContext http, ReconciliationService service, CancellationToken ct) =>
            RunAsync(async () =>
            {
                var actor = Guid.TryParse(http.Request.Headers["X-Actor-Id"].ToString(), out var parsed) ? parsed : Guid.Empty;
                await service.MarkDifferenceResolvedAsync(differenceId, request.Reason, actor, ct);
                return Results.NoContent();
            }));

        // What Reconciliation knows about one payment (copy built from the events).
        group.MapGet("/payments/{reference}", async (string reference, ReconciliationDbContext db, CancellationToken ct) =>
        {
            var payment = await db.PaymentSnapshots.AsNoTracking().FirstOrDefaultAsync(p => p.Reference == reference, ct);
            return payment is null ? Results.NotFound(new { error = "No event was received for this payment." }) : Results.Ok(payment);
        });

        return app;
    }

    private static ReportListItem ToItem(ReconciliationReport report, string billerCode) =>
        new(report.Id, billerCode, report.ReportDate, report.Status, report.MatchedCount, report.DifferenceCount, report.ErrorMessage, report.CreatedAt);

    private static async Task<IResult> RunAsync(Func<Task<IResult>> action)
    {
        try
        {
            return await action();
        }
        catch (ReconciliationException ex)
        {
            return ex.Kind switch
            {
                ReconciliationErrorKind.NotFound => Results.NotFound(new { error = ex.Message }),
                ReconciliationErrorKind.Conflict => Results.Conflict(new { error = ex.Message }),
                _ => Results.BadRequest(new { error = ex.Message }),
            };
        }
    }
}
