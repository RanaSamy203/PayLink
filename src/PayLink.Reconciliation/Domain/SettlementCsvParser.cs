using System.Globalization;

namespace PayLink.Reconciliation.Domain;

public sealed record SettlementEntry(string Reference, decimal Amount, SettlementStatus Status, DateOnly? TransactionDate);

public sealed record ParseResult(IReadOnlyList<SettlementEntry> Entries, IReadOnlyList<string> Errors);

/// <summary>
/// Reads a biller settlement file (team decision 23). The format is a CSV with the header
/// "reference,amount,status,date"; status is SUCCESS or FAILED; date (yyyy-MM-dd) is optional.
/// </summary>
public static class SettlementCsvParser
{
    public static ParseResult Parse(string? csv)
    {
        var entries = new List<SettlementEntry>();
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(csv))
        {
            errors.Add("The file is empty.");
            return new ParseResult(entries, errors);
        }

        var lines = csv.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0).ToList();
        var header = lines[0].Split(',').Select(h => h.Trim().ToLowerInvariant()).ToArray();
        var referenceColumn = Array.IndexOf(header, "reference");
        var amountColumn = Array.IndexOf(header, "amount");
        var statusColumn = Array.IndexOf(header, "status");
        var dateColumn = Array.IndexOf(header, "date");

        if (referenceColumn < 0 || amountColumn < 0 || statusColumn < 0)
        {
            errors.Add("The header must contain reference, amount and status.");
            return new ParseResult(entries, errors);
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 1; i < lines.Count; i++)
        {
            var row = i;
            var columns = lines[i].Split(',').Select(c => c.Trim()).ToArray();
            var rowErrors = errors.Count;

            string? Column(int index) => index >= 0 && index < columns.Length ? columns[index] : null;

            var reference = Column(referenceColumn);
            if (string.IsNullOrWhiteSpace(reference))
            {
                errors.Add($"Row {row}: the reference is missing.");
            }
            else if (!seen.Add(reference))
            {
                errors.Add($"Row {row}: the reference {reference} appears more than once.");
            }

            if (!decimal.TryParse(Column(amountColumn), NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) || amount < 0 || decimal.Round(amount, 2) != amount)
            {
                errors.Add($"Row {row}: the amount '{Column(amountColumn)}' is not valid.");
            }

            SettlementStatus status = default;
            var statusText = Column(statusColumn)?.ToUpperInvariant();
            if (statusText == "SUCCESS")
            {
                status = SettlementStatus.Success;
            }
            else if (statusText == "FAILED")
            {
                status = SettlementStatus.Failed;
            }
            else
            {
                errors.Add($"Row {row}: the status '{Column(statusColumn)}' must be SUCCESS or FAILED.");
            }

            DateOnly? date = null;
            var dateText = Column(dateColumn);
            if (!string.IsNullOrWhiteSpace(dateText))
            {
                if (DateOnly.TryParseExact(dateText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
                {
                    date = parsed;
                }
                else
                {
                    errors.Add($"Row {row}: the date '{dateText}' must be yyyy-MM-dd.");
                }
            }

            if (errors.Count == rowErrors)
            {
                entries.Add(new SettlementEntry(reference!, amount, status, date));
            }
        }

        if (entries.Count == 0 && errors.Count == 0)
        {
            errors.Add("The file has no payment rows.");
        }

        return new ParseResult(entries, errors);
    }
}
