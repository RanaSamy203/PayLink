using PayLink.Reconciliation.Domain;

namespace PayLink.Tests.Reconciliation;

public class ReconciliationEngineTests
{
    private static PaymentView Payment(string reference, decimal amount, SnapshotStatus status) => new(reference, amount, status);

    private static SettlementEntry Entry(string reference, decimal amount, SettlementStatus status) => new(reference, amount, status, null);

    [Fact]
    public void EverythingMatches_NoDifferences()
    {
        var result = ReconciliationEngine.Compare(
            [Payment("P100", 100m, SnapshotStatus.Completed), Payment("P102", 50m, SnapshotStatus.Failed)],
            [Entry("P100", 100m, SettlementStatus.Success)]);

        Assert.Equal(2, result.Matched);
        Assert.Empty(result.Differences);
        Assert.Empty(result.Resolutions);
    }

    [Fact]
    public void PaymentFailedAtPaylinkButPaidAtBiller_IsAStatusMismatch()
    {
        // Hard case 7: the settlement file lists a payment PayLink has as Failed.
        var result = ReconciliationEngine.Compare(
            [Payment("P1", 100m, SnapshotStatus.Failed)],
            [Entry("P1", 100m, SettlementStatus.Success)]);

        var difference = Assert.Single(result.Differences);
        Assert.Equal(DifferenceType.StatusMismatch, difference.Type);
        Assert.Equal("P1", difference.Reference);
        Assert.Equal(0, result.Matched);
    }

    [Fact]
    public void CompletedAtPaylinkButMissingAtBiller_IsFlagged()
    {
        var result = ReconciliationEngine.Compare([Payment("P101", 100m, SnapshotStatus.Completed)], []);

        var difference = Assert.Single(result.Differences);
        Assert.Equal(DifferenceType.MissingAtBiller, difference.Type);
    }

    [Fact]
    public void ListedByBillerButUnknownToPaylink_IsFlagged()
    {
        var result = ReconciliationEngine.Compare([], [Entry("P999", 10m, SettlementStatus.Success)]);

        var difference = Assert.Single(result.Differences);
        Assert.Equal(DifferenceType.MissingAtPaylink, difference.Type);
        Assert.Equal("P999", difference.Reference);
    }

    [Fact]
    public void DifferentAmounts_AreFlagged()
    {
        var result = ReconciliationEngine.Compare(
            [Payment("P1", 100m, SnapshotStatus.Completed)],
            [Entry("P1", 90m, SettlementStatus.Success)]);

        var difference = Assert.Single(result.Differences);
        Assert.Equal(DifferenceType.AmountMismatch, difference.Type);
    }

    [Fact]
    public void FailedAtPaylinkAndNotListed_IsAMatch()
    {
        var result = ReconciliationEngine.Compare([Payment("P1", 100m, SnapshotStatus.Failed)], []);

        Assert.Equal(1, result.Matched);
        Assert.Empty(result.Differences);
    }

    [Fact]
    public void UnknownPaymentListedAsPaid_BecomesCompleted()
    {
        var result = ReconciliationEngine.Compare(
            [Payment("P1", 100m, SnapshotStatus.Unknown)],
            [Entry("P1", 100m, SettlementStatus.Success)]);

        var resolution = Assert.Single(result.Resolutions);
        Assert.Equal(new Resolution("P1", SnapshotStatus.Completed), resolution);
        Assert.Empty(result.Differences);
    }

    [Fact]
    public void UnknownPaymentNotListed_BecomesFailed()
    {
        var result = ReconciliationEngine.Compare([Payment("P1", 100m, SnapshotStatus.Unknown)], []);

        Assert.Equal(SnapshotStatus.Failed, Assert.Single(result.Resolutions).ResolvedStatus);
    }

    [Fact]
    public void UnknownPaymentListedAsFailed_BecomesFailed()
    {
        var result = ReconciliationEngine.Compare(
            [Payment("P1", 100m, SnapshotStatus.Unknown)],
            [Entry("P1", 100m, SettlementStatus.Failed)]);

        Assert.Equal(SnapshotStatus.Failed, Assert.Single(result.Resolutions).ResolvedStatus);
    }
}
