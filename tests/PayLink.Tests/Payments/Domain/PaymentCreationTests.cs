using PayLink.Api.Modules.Payments.Domain;

namespace PayLink.Tests.Payments.Domain;

public class PaymentCreationTests
{
    [Fact]
    public void New_payment_starts_as_Initiated()
    {
        var payment = PaymentTestData.NewPayment();

        Assert.Equal(PaymentStatus.Initiated, payment.Status);
    }

    [Fact]
    public void New_payment_already_has_first_history_row_null_to_Initiated()
    {
        var payment = PaymentTestData.NewPayment();

        var row = Assert.Single(payment.StatusChanges);
        Assert.Null(row.FromStatus);
        Assert.Equal(PaymentStatus.Initiated, row.ToStatus);
        Assert.Equal(payment.Id, row.PaymentId);
    }
}