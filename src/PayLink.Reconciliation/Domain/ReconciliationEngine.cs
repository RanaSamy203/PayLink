using System.Globalization;

namespace PayLink.Reconciliation.Domain;

public sealed record PaymentView(string Reference, decimal Amount, SnapshotStatus Status);

public sealed record Difference(DifferenceType Type, string Reference, string Details);

/// <summary>A payment that was Unknown and is now known. ResolvedStatus is Completed or Failed.</summary>
public sealed record Resolution(string Reference, SnapshotStatus ResolvedStatus);

public sealed record ReconciliationResult(int Matched, IReadOnlyList<Difference> Differences, IReadOnlyList<Resolution> Resolutions);

/// <summary>
/// Compares PayLink's payments of one biller with the biller's settlement entries (FR-26).
/// It only decides; saving and publishing happen in ReconciliationService.
/// </summary>
public static class ReconciliationEngine
{
    private static string Money(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    public static ReconciliationResult Compare(IEnumerable<PaymentView> payments, IEnumerable<SettlementEntry> entries)
    {
        var entryByReference = entries.ToDictionary(e => e.Reference, StringComparer.Ordinal);
        var paymentReferences = new HashSet<string>(StringComparer.Ordinal);
        var differences = new List<Difference>();
        var resolutions = new List<Resolution>();
        var matched = 0;

        foreach (var payment in payments)
        {
            paymentReferences.Add(payment.Reference);
            var found = entryByReference.TryGetValue(payment.Reference, out var entry);

            if (payment.Status == SnapshotStatus.Unknown)
            {
                // Life cycle: listed as paid -> Completed; not listed (or refused) -> Failed. Never refunded automatically here.
                var resolved = found && entry!.Status == SettlementStatus.Success ? SnapshotStatus.Completed : SnapshotStatus.Failed;
                resolutions.Add(new Resolution(payment.Reference, resolved));
                continue;
            }

            if (!found)
            {
                if (payment.Status == SnapshotStatus.Completed)
                {
                    differences.Add(new Difference(DifferenceType.MissingAtBiller, payment.Reference, $"PayLink has the payment as Completed ({Money(payment.Amount)} EGP) but the biller did not list it."));
                }
                else
                {
                    matched++;
                }

                continue;
            }

            var ok = true;
            if (payment.Amount != entry!.Amount)
            {
                ok = false;
                differences.Add(new Difference(DifferenceType.AmountMismatch, payment.Reference, $"PayLink has {Money(payment.Amount)} EGP, the biller has {Money(entry.Amount)} EGP."));
            }

            var statusMatches = (payment.Status == SnapshotStatus.Completed && entry.Status == SettlementStatus.Success)
                || (payment.Status == SnapshotStatus.Failed && entry.Status == SettlementStatus.Failed);
            if (!statusMatches)
            {
                ok = false;
                differences.Add(new Difference(DifferenceType.StatusMismatch, payment.Reference, $"PayLink has the payment as {payment.Status}, the biller has it as {entry.Status}."));
            }

            if (ok)
            {
                matched++;
            }
        }

        foreach (var entry in entryByReference.Values.Where(e => !paymentReferences.Contains(e.Reference)))
        {
            differences.Add(new Difference(DifferenceType.MissingAtPaylink, entry.Reference, $"The biller lists {entry.Reference} ({Money(entry.Amount)} EGP, {entry.Status}) but PayLink has no such payment."));
        }

        return new ReconciliationResult(matched, differences, resolutions);
    }
}
