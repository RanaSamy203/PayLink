using PayLink.Api.Modules.Payments.Domain;
using static PayLink.Api.Modules.Payments.Domain.PaymentStatus;

namespace PayLink.Tests.Payments.Domain;

public static class PaymentTestData
{
    public static readonly IReadOnlyList<(PaymentStatus From, PaymentStatus To)> Allowed =
    [
        (Initiated, FundsHeld),
        (Initiated, Rejected),
        (FundsHeld, SentToBiller),
        (SentToBiller, Completed),
        (SentToBiller, Failed),
        (SentToBiller, Unknown),
        (Unknown, Completed),
        (Unknown, Failed),
        (Failed, Refunded)
    ];

    public static readonly IReadOnlyList<PaymentStatus> AllStatuses = Enum.GetValues<PaymentStatus>();
    public static readonly IReadOnlyList<PaymentStatus> FinalStatuses = [Completed, Rejected, Refunded];

    public static IEnumerable<object[]> AllowedCases() =>
        Allowed.Select(t => new object[] { t.From, t.To });

    // Full 8x8 matrix minus the allowed list (includes self-transitions).
    public static IEnumerable<object[]> DisallowedCases() =>
        from From in AllStatuses
        from to in AllStatuses
        where !Allowed.Contains((From, to))
        select new object[] { From, to };

    public static IEnumerable<object[]> FinalStateCases() =>
        from From in FinalStatuses
        from to in AllStatuses
        select new object[] { From, to };

    public static IEnumerable<object[]> UnknownForbiddenCases() =>
        new[] { Refunded, Rejected, FundsHeld, SentToBiller, Initiated }
            .Select(to => new object[] { to });

    // Legal route from Initiated to each status, used to arrange a payment in any state.
    private static readonly Dictionary<PaymentStatus, PaymentStatus[]> Routes = new()
    {
        [Initiated] = [],
        [FundsHeld] = [FundsHeld],
        [SentToBiller] = [FundsHeld, SentToBiller],
        [Completed] = [FundsHeld, SentToBiller, Completed],
        [Failed] = [FundsHeld, SentToBiller, Failed],
        [Unknown] = [FundsHeld, SentToBiller, Unknown],
        [Rejected] = [Rejected],
        [Refunded] = [FundsHeld, SentToBiller, Failed, Refunded]
    };

    public static Payment NewPayment() =>
        Payment.Create(
            reference: "PAY-0001",
            customerId: Guid.NewGuid(),
            serviceId: Guid.NewGuid(),
            idempotencyKey: "idem-1",
            requestHash: "hash-1",
            billAccountRef: "ACC-123",
            amount: 100.00m,
            fee: 2.50m,
            total: 102.50m,
            createdAt: DateTimeOffset.UtcNow.AddMinutes(-5));

    public static Payment InStatus(PaymentStatus status)
    {
        var payment = NewPayment();
        foreach (var step in Routes[status])
            payment.TransitionTo(step, "TEST_SETUP");
        return payment;
    }
}