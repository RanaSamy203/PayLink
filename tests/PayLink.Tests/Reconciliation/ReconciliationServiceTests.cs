using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PayLink.Contracts;
using PayLink.Infrastructure.Messaging;
using PayLink.Reconciliation.Domain;
using PayLink.Reconciliation.Persistence;
using PayLink.Reconciliation.Services;
using PayLink.Tests.TestSupport;

namespace PayLink.Tests.Reconciliation;

public class ReconciliationServiceTests
{
    private static readonly DateOnly Day = new(2026, 12, 12);

    private readonly ReconciliationDbContext _db;
    private readonly ReconciliationService _service;
    private readonly PaymentProjectionService _projection;
    private readonly ManualClock _clock = new(new DateTimeOffset(2026, 12, 12, 22, 0, 0, TimeSpan.Zero));
    private readonly List<PaymentReconciledEvent> _reconciled = [];
    private readonly List<AdminActionPerformedEvent> _audit = [];

    public ReconciliationServiceTests()
    {
        var options = new DbContextOptionsBuilder<ReconciliationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _db = new ReconciliationDbContext(options);

        var bus = new InMemoryEventBus(NullLogger<InMemoryEventBus>.Instance);
        bus.SubscribeAsync<PaymentReconciledEvent>("test", (e, _) =>
        {
            _reconciled.Add(e);
            return Task.CompletedTask;
        }).GetAwaiter().GetResult();
        bus.SubscribeAsync<AdminActionPerformedEvent>("test", (e, _) =>
        {
            _audit.Add(e);
            return Task.CompletedTask;
        }).GetAwaiter().GetResult();

        _service = new ReconciliationService(_db, bus, _clock, NullLogger<ReconciliationService>.Instance);
        _projection = new PaymentProjectionService(_db, _clock, NullLogger<PaymentProjectionService>.Instance);
    }

    private Task Event(string reference, SnapshotStatus status, decimal amount = 100m, DateTime? at = null, Guid? eventId = null) =>
        _projection.ApplyAsync(eventId ?? Guid.NewGuid(), at ?? _clock.GetUtcNow().UtcDateTime, reference, "ELECTROCO", amount, status);

    [Fact]
    public async Task Projection_StoresTheBusinessDayInCairoTime()
    {
        // 22:30 UTC is already the next day in Cairo.
        await Event("P1", SnapshotStatus.Completed, at: new DateTime(2026, 12, 12, 22, 30, 0, DateTimeKind.Utc));

        var snapshot = await _db.PaymentSnapshots.SingleAsync();
        Assert.Equal(new DateOnly(2026, 12, 13), snapshot.PaymentDate);
    }

    [Fact]
    public async Task Projection_IgnoresARepeatedEvent()
    {
        var eventId = Guid.NewGuid();

        await Event("P1", SnapshotStatus.Completed, eventId: eventId);
        var again = await _projection.ApplyAsync(eventId, _clock.GetUtcNow().UtcDateTime, "P1", "ELECTROCO", 100m, SnapshotStatus.Failed);

        Assert.False(again);
        Assert.Equal(SnapshotStatus.Completed, (await _db.PaymentSnapshots.SingleAsync()).Status);
    }

    [Fact]
    public async Task Projection_IgnoresAnEventOlderThanTheLastOne()
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        await Event("P1", SnapshotStatus.Completed, at: now);

        await Event("P1", SnapshotStatus.Unknown, at: now.AddMinutes(-5));

        Assert.Equal(SnapshotStatus.Completed, (await _db.PaymentSnapshots.SingleAsync()).Status);
    }

    [Fact]
    public async Task Projection_AppliesALaterEvent()
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        await Event("P1", SnapshotStatus.Unknown, at: now);

        await Event("P1", SnapshotStatus.Completed, at: now.AddMinutes(5));

        Assert.Equal(SnapshotStatus.Completed, (await _db.PaymentSnapshots.SingleAsync()).Status);
    }

    [Fact]
    public async Task Reconcile_ResolvesAnUnknownPaymentAndPublishesTheResult()
    {
        await Event("P1", SnapshotStatus.Unknown);
        await Event("P2", SnapshotStatus.Completed);

        var summary = await _service.ProcessAsync("electroco", Day, "f.csv", "reference,amount,status\nP1,100.00,SUCCESS\nP2,100.00,SUCCESS\n");

        Assert.Equal(ReportStatus.Complete, summary.Status);
        Assert.Equal(1, summary.Matched);
        Assert.Equal(0, summary.Differences);
        Assert.Equal(1, summary.ResolvedUnknown);
        var published = Assert.Single(_reconciled);
        Assert.Equal("P1", published.Reference);
        Assert.Equal("Completed", published.ResolvedStatus);
        Assert.Equal(summary.ReportId, published.ReportId);
        Assert.Equal(SnapshotStatus.Completed, (await _db.PaymentSnapshots.FindAsync("P1"))!.Status);
    }

    [Fact]
    public async Task Reconcile_FlagsAPaymentThatPaylinkHasAsFailed()
    {
        await Event("P1", SnapshotStatus.Failed);

        var summary = await _service.ProcessAsync("ELECTROCO", Day, "f.csv", "reference,amount,status\nP1,100.00,SUCCESS\n");

        Assert.Equal(1, summary.Differences);
        var difference = await _db.Differences.SingleAsync();
        Assert.Equal(DifferenceType.StatusMismatch, difference.Type);
        Assert.False(difference.Resolved);
        Assert.Equal(SnapshotStatus.Failed, (await _db.PaymentSnapshots.FindAsync("P1"))!.Status);
        Assert.Empty(_reconciled);
    }

    [Fact]
    public async Task Reconcile_ABadFile_IsIncompleteAndChangesNothing()
    {
        await Event("P1", SnapshotStatus.Unknown);

        var summary = await _service.ProcessAsync("ELECTROCO", Day, "f.csv", "reference,amount,status\nP1,abc,SUCCESS\n");

        Assert.Equal(ReportStatus.Incomplete, summary.Status);
        Assert.NotNull(summary.Error);
        Assert.Equal(SnapshotStatus.Unknown, (await _db.PaymentSnapshots.FindAsync("P1"))!.Status);
        Assert.Empty(_reconciled);
    }

    [Fact]
    public async Task Reconcile_AfterAnIncompleteRun_CanBeRunAgain()
    {
        await Event("P1", SnapshotStatus.Unknown);
        await _service.ProcessAsync("ELECTROCO", Day, "f.csv", string.Empty);

        var summary = await _service.ProcessAsync("ELECTROCO", Day, "f.csv", "reference,amount,status\nP1,100.00,SUCCESS\n");

        Assert.Equal(ReportStatus.Complete, summary.Status);
        Assert.Equal(1, await _db.SettlementFiles.CountAsync());
        Assert.Single(_reconciled);
    }

    [Fact]
    public async Task Reconcile_ADayThatIsAlreadyDone_IsAConflict()
    {
        await _service.ProcessAsync("ELECTROCO", Day, "f.csv", "reference,amount,status\nP9,10.00,SUCCESS\n");

        var ex = await Assert.ThrowsAsync<ReconciliationException>(() =>
            _service.ProcessAsync("ELECTROCO", Day, "f.csv", "reference,amount,status\nP9,10.00,SUCCESS\n"));

        Assert.Equal(ReconciliationErrorKind.Conflict, ex.Kind);
    }

    [Fact]
    public async Task MarkingADifferenceResolved_NeedsAReasonAndIsAudited()
    {
        await _service.ProcessAsync("ELECTROCO", Day, "f.csv", "reference,amount,status\nP9,10.00,SUCCESS\n");
        var difference = await _db.Differences.SingleAsync();

        await Assert.ThrowsAsync<ReconciliationException>(() => _service.MarkDifferenceResolvedAsync(difference.Id, " ", Guid.Empty));

        var actor = Guid.NewGuid();
        await _service.MarkDifferenceResolvedAsync(difference.Id, "Checked with the biller", actor);

        Assert.True((await _db.Differences.SingleAsync()).Resolved);
        var audit = Assert.Single(_audit);
        Assert.Equal("RECONCILIATION_DIFFERENCE_RESOLVED", audit.Action);
        Assert.Equal(actor, audit.ActorId);
        Assert.Equal("Checked with the biller", audit.Reason);
    }
}
