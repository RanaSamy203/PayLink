namespace PayLink.Contracts;

/// <summary>
/// Base type of every event that travels between modules or services.
/// EventId identifies the event; consumers use it to ignore duplicates (delivery is at least once).
/// </summary>
public abstract record IntegrationEvent(Guid EventId, DateTime OccurredAt);

/// <summary>Published by Payment Processing when a payment reaches Completed.</summary>
public sealed record PaymentCompletedEvent(
    Guid EventId,
    DateTime OccurredAt,
    Guid PaymentId,
    string Reference,
    Guid CustomerId,
    string CustomerPhone,
    string BillerCode,
    decimal Amount,
    decimal Fee) : IntegrationEvent(EventId, OccurredAt);

/// <summary>Published by Payment Processing when a payment reaches Failed.</summary>
public sealed record PaymentFailedEvent(
    Guid EventId,
    DateTime OccurredAt,
    Guid PaymentId,
    string Reference,
    Guid CustomerId,
    string CustomerPhone,
    string BillerCode,
    decimal Amount,
    string Reason) : IntegrationEvent(EventId, OccurredAt);

/// <summary>Published by Payment Processing when a payment reaches Unknown (biller timeout).</summary>
public sealed record PaymentUnknownEvent(
    Guid EventId,
    DateTime OccurredAt,
    Guid PaymentId,
    string Reference,
    Guid CustomerId,
    string CustomerPhone,
    string BillerCode,
    decimal Amount) : IntegrationEvent(EventId, OccurredAt);

/// <summary>
/// Published by Reconciliation for a payment that was Unknown and was resolved by a settlement file.
/// ResolvedStatus is "Completed" (listed in the file) or "Failed" (not found). Payment Processing applies it.
/// </summary>
public sealed record PaymentReconciledEvent(
    Guid EventId,
    DateTime OccurredAt,
    string Reference,
    string ResolvedStatus,
    Guid ReportId) : IntegrationEvent(EventId, OccurredAt);

/// <summary>Published after an admin or support action; the audit log (FR-25) stores it.</summary>
public sealed record AdminActionPerformedEvent(
    Guid EventId,
    DateTime OccurredAt,
    Guid ActorId,
    string Action,
    string EntityType,
    Guid EntityId,
    string Details,
    string Reason) : IntegrationEvent(EventId, OccurredAt);
