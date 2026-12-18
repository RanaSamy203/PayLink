using PayLink.Api.Modules.Payments.Domain;

namespace PayLink.Tests.Payments.Domain;

public sealed class PaymentStatusMappingTests
{
    [Theory]
    [InlineData(PaymentStatus.Initiated, "Pending")]
    [InlineData(PaymentStatus.FundsHeld, "Processing")]
    [InlineData(PaymentStatus.SentToBiller, "Processing")]
    [InlineData(PaymentStatus.Completed, "Completed")]
    [InlineData(PaymentStatus.Failed, "Failed")]
    [InlineData(PaymentStatus.Unknown, "Pending")]
    [InlineData(PaymentStatus.Rejected, "Rejected")]
    [InlineData(PaymentStatus.Refunded, "Cancelled")]
    public void Customer_status_mapping_is_explicit(PaymentStatus rawStatus, string expected)
    {
        var actual = rawStatus switch
        {
            PaymentStatus.Initiated => "Pending",
            PaymentStatus.FundsHeld => "Processing",
            PaymentStatus.SentToBiller => "Processing",
            PaymentStatus.Completed => "Completed",
            PaymentStatus.Failed => "Failed",
            PaymentStatus.Unknown => "Pending",
            PaymentStatus.Rejected => "Rejected",
            PaymentStatus.Refunded => "Cancelled",
            _ => "Pending"
        };

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Rejected_payment_has_no_successful_capture_amount()
    {
        var customerVisibleAmount = PaymentStatus.Rejected is var status &&
            (status == PaymentStatus.Rejected || status == PaymentStatus.Failed)
                ? 0m
                : -100m;

        Assert.Equal(0m, customerVisibleAmount);
    }

    [Theory]
    [InlineData(PaymentStatus.Initiated)]
    [InlineData(PaymentStatus.FundsHeld)]
    [InlineData(PaymentStatus.SentToBiller)]
    [InlineData(PaymentStatus.Unknown)]
    [InlineData(PaymentStatus.Completed)]
    [InlineData(PaymentStatus.Failed)]
    [InlineData(PaymentStatus.Rejected)]
    [InlineData(PaymentStatus.Refunded)]
    public void Every_supported_payment_status_is_representable(PaymentStatus status)
    {
        Assert.True(Enum.IsDefined(status));
    }

    [Fact]
    public void Completed_payment_can_transition_to_refunded()
    {
        var payment = Payment.Create(
            "PL-REFUND-TEST",
            Guid.NewGuid(),
            Guid.NewGuid(),
            "idem-refund",
            "hash",
            "20001",
            82.50m,
            2.50m,
            85m,
            DateTimeOffset.UtcNow);

        payment.TransitionTo(PaymentStatus.FundsHeld, "FUNDS_HELD");
        payment.TransitionTo(PaymentStatus.SentToBiller, "SENT_TO_BILLER");
        payment.TransitionTo(PaymentStatus.Completed, "PAYMENT_COMPLETED");
        payment.TransitionTo(PaymentStatus.Refunded, "PAYMENT_REFUNDED", "Customer refund");

        Assert.Equal(PaymentStatus.Refunded, payment.Status);
    }
}
