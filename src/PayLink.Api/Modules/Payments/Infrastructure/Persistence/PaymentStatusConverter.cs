using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using PayLink.Api.Modules.Payments.Domain;

namespace PayLink.Api.Modules.Payments.Infrastructure.Persistence;

public sealed class PaymentStatusConverter : ValueConverter<PaymentStatus, string>
{
    private static readonly Dictionary<PaymentStatus, string> ToDb = new()
    {
        [PaymentStatus.Initiated] = "INITIATED",
        [PaymentStatus.FundsHeld] = "FUNDS_HELD",
        [PaymentStatus.SentToBiller] = "SENT_TO_BILLER",
        [PaymentStatus.Completed] = "COMPLETED",
        [PaymentStatus.Failed] = "FAILED",
        [PaymentStatus.Unknown] = "UNKNOWN",
        [PaymentStatus.Rejected] = "REJECTED",
        [PaymentStatus.Refunded] = "REFUNDED"
    };

    private static readonly Dictionary<string, PaymentStatus> FromDb =
        ToDb.ToDictionary(kv => kv.Value, kv => kv.Key);

    public PaymentStatusConverter()
        : base(s => ToDb[s], v => FromDb[v]) { }

    /// <summary>SQL fragment for the CHECK constraint, built from the same map as the converter.</summary>
    public static string CheckConstraintSql(string column) =>
        $"[{column}] IN ({string.Join(", ", ToDb.Values.Select(v => $"'{v}'"))})";
}