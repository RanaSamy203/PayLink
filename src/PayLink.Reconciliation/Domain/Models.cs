namespace PayLink.Reconciliation.Domain;

/// <summary>Status of a payment as far as Reconciliation cares (copied from the payment events).</summary>
public enum SnapshotStatus
{
    Completed,
    Failed,
    Unknown,
}

/// <summary>Status the biller writes in its settlement file.</summary>
public enum SettlementStatus
{
    Success,
    Failed,
}

public enum DifferenceType
{
    MissingAtPaylink,
    MissingAtBiller,
    AmountMismatch,
    StatusMismatch,
}

public enum ReportStatus
{
    Complete,
    Incomplete,
}

/// <summary>
/// Reconciliation's own copy of the payments, built from the payment events.
/// It does not read the Payment module's tables, so the two services stay independent (docs/adr/0003).
/// </summary>
public sealed class PaymentSnapshot
{
    public string Reference { get; set; } = string.Empty;

    public string BillerCode { get; set; } = string.Empty;

    public decimal Amount { get; set; }

    public SnapshotStatus Status { get; set; }

    /// <summary>Business day (Africa/Cairo) of the first event of this payment.</summary>
    public DateOnly PaymentDate { get; set; }

    public DateTime LastEventAt { get; set; }
}

public sealed class SettlementFile
{
    public Guid Id { get; set; }

    public string BillerCode { get; set; } = string.Empty;

    public DateOnly SettlementDate { get; set; }

    public string FileName { get; set; } = string.Empty;

    public DateTime ReceivedAt { get; set; }

    public List<SettlementRecord> Records { get; set; } = [];

    public ReconciliationReport? Report { get; set; }
}

public sealed class SettlementRecord
{
    public Guid Id { get; set; }

    public Guid SettlementFileId { get; set; }

    public string PaymentReference { get; set; } = string.Empty;

    public decimal Amount { get; set; }

    public SettlementStatus BillerStatus { get; set; }

    public DateOnly? TransactionDate { get; set; }
}

public sealed class ReconciliationReport
{
    public Guid Id { get; set; }

    public Guid SettlementFileId { get; set; }

    public DateOnly ReportDate { get; set; }

    public ReportStatus Status { get; set; }

    public int MatchedCount { get; set; }

    public int DifferenceCount { get; set; }

    public string? ErrorMessage { get; set; }

    public DateTime CreatedAt { get; set; }

    public List<ReconciliationDifference> Differences { get; set; } = [];
}

public sealed class ReconciliationDifference
{
    public Guid Id { get; set; }

    public Guid ReportId { get; set; }

    public string? PaymentReference { get; set; }

    public DifferenceType Type { get; set; }

    public string Details { get; set; } = string.Empty;

    /// <summary>True after a support employee has reviewed the difference (FR-26).</summary>
    public bool Resolved { get; set; }
}

public sealed class ProcessedEvent
{
    public string Consumer { get; set; } = string.Empty;

    public Guid EventId { get; set; }

    public DateTime ProcessedAt { get; set; }
}
