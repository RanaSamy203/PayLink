namespace PayLink.Tests.Payments.Integration;

public sealed class PaymentSqlServerTests
{
    [Fact(Skip = "Requires PAYLINK_TEST_SQL real SQL Server or Docker Testcontainers; not available in this environment.")]
    public void UniqueIdempotencyRace_UnderParallelRequests()
    {
    }

    [Fact(Skip = "Requires PAYLINK_TEST_SQL real SQL Server or Docker Testcontainers; not available in this environment.")]
    public void ParallelPayments_BalanceCoversOnlyOne()
    {
    }
}
