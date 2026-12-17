using PayLink.Api.Modules.Payments.Domain;
using PayLink.Api.Modules.Payments.Domain.States;

namespace PayLink.Tests.Payments.Domain;

public sealed class CompletedFinalTest
{
    [Fact]
    public void CompletedCannotTransitionToRefunded()
    {
        var payment = PaymentTestData.InStatus(PaymentStatus.Completed);

        Assert.Throws<InvalidPaymentTransitionException>(() =>
            payment.TransitionTo(PaymentStatus.Refunded, "INVALID"));
        Assert.Equal(PaymentStatus.Completed, payment.Status);
    }
}
