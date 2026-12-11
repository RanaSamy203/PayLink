using PayLink.Api.Modules.Payments.Domain;
using static PayLink.Api.Modules.Payments.Domain.PaymentStatus;

namespace PayLink.Tests.Payments.Domain;

public class PaymentLifecyclePathTests
{
    private static void Walk(Payment payment, params PaymentStatus[] path)
    {
        foreach (var step in path)
            payment.TransitionTo(step, "PATH_STEP");
    }

    [Fact]
    public void Happy_path_ends_Completed()
    {
        var payment = PaymentTestData.NewPayment();

        Walk(payment, FundsHeld, SentToBiller, Completed);

        Assert.Equal(Completed, payment.Status);
        Assert.Equal(4, payment.StatusChanges.Count); // creation + 3 transitions
    }

    [Fact]
    public void Failure_path_ends_Refunded()
    {
        var payment = PaymentTestData.NewPayment();

        Walk(payment, FundsHeld, SentToBiller, Failed, Refunded);

        Assert.Equal(Refunded, payment.Status);
        Assert.Equal(5, payment.StatusChanges.Count);
    }

    [Fact]
    public void Timeout_path_can_end_Completed()
    {
        var payment = PaymentTestData.NewPayment();

        Walk(payment, FundsHeld, SentToBiller, Unknown, Completed);

        Assert.Equal(Completed, payment.Status);
    }

    [Fact]
    public void Timeout_path_can_end_Failed()
    {
        var payment = PaymentTestData.NewPayment();

        Walk(payment, FundsHeld, SentToBiller, Unknown, Failed);

        Assert.Equal(Failed, payment.Status);
    }
}