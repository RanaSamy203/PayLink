using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PayLink.Api.Modules.Finance;
using PayLink.Contracts;
using PayLink.Tests.TestSupport;

namespace PayLink.Tests.Finance;

public class FinanceTests
{
    private readonly string _database = Guid.NewGuid().ToString();
    private readonly Customer _customer = new() { Id = Guid.NewGuid(), WalletId = Guid.NewGuid() };
    private readonly Agent _agent = new() { Id = Guid.NewGuid(), WalletId = Guid.NewGuid() };
    private readonly ManualClock _clock = new(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));

    private sealed class Monitor : IOptionsMonitor<FinanceOptions>
    {
        public FinanceOptions CurrentValue { get; } = new();
        public FinanceOptions Get(string? name) => CurrentValue;
        public IDisposable? OnChange(Action<FinanceOptions, string?> listener) => null;
    }

    private FinanceDbContext Db() =>
        new(new DbContextOptionsBuilder<FinanceDbContext>().UseInMemoryDatabase(_database).Options);

    private WalletService Service() => new(Db(), new Monitor(), _clock);

    private async Task SeedAsync(decimal balance)
    {
        await using var db = Db();
        db.Wallets.AddRange(
            new Wallet { Id = _customer.WalletId },
            new Wallet { Id = _agent.WalletId },
            new Wallet { Id = Wallet.PaylinkFeesId, Type = WalletType.PaylinkFees });
        db.Customers.Add(_customer);
        db.Agents.Add(_agent);
        await db.SaveChangesAsync();
        await Service().TopUpAsync(_customer.WalletId, balance, "seed");
    }

    private HoldRequest Request(decimal amount, decimal fee = 0, Guid? agent = null) =>
        new(Guid.NewGuid(), _customer.Id, amount, fee, agent);

    private Task<WalletBalance> Balance(Guid walletId) => Service().GetBalanceAsync(walletId);

    [Fact]
    public async Task Hold_then_complete_charges_once_and_pays_commission()
    {
        await SeedAsync(1000m);
        var request = Request(100m, 2.50m, _agent.Id);

        Assert.True((await Service().HoldAsync(request)).Success);
        Assert.True((await Service().HoldAsync(request)).Success);
        Assert.Equal(new WalletBalance(897.50m, 102.50m), await Balance(_customer.WalletId));

        await Service().CompleteAsync(request.PaymentId);
        await Service().CompleteAsync(request.PaymentId);

        Assert.Equal(new WalletBalance(897.50m, 0m), await Balance(_customer.WalletId));
        Assert.Equal(1.00m, (await Balance(_agent.WalletId)).Available);
        Assert.Equal(1.50m, (await Balance(Wallet.PaylinkFeesId)).Available);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service().ReleaseAsync(request.PaymentId, "late"));
    }

    [Fact]
    public async Task Release_returns_the_money_once()
    {
        await SeedAsync(1000m);
        var request = Request(200m);
        await Service().HoldAsync(request);

        await Service().ReleaseAsync(request.PaymentId, "biller refused");
        await Service().ReleaseAsync(request.PaymentId, "biller refused");

        Assert.Equal(new WalletBalance(1000m, 0m), await Balance(_customer.WalletId));
    }

    [Theory]
    [InlineData(200, "insufficient funds")]
    [InlineData(4.99, "below minimum")]
    [InlineData(10000.01, "above maximum single payment")]
    [InlineData(5000.01, "daily limit exceeded")]
    public async Task Hold_is_rejected_with_a_reason(double amount, string reason)
    {
        await SeedAsync(100m);

        var result = await Service().HoldAsync(Request((decimal)amount));

        Assert.Equal(reason, result.RejectionReason);
        Assert.Equal(new WalletBalance(100m, 0m), await Balance(_customer.WalletId));
    }

    [Fact]
    public async Task Concurrent_payments_never_make_the_balance_negative()
    {
        await SeedAsync(100m);

        var results = await Task.WhenAll(Enumerable.Range(0, 20)
            .Select(_ => Task.Run(() => Service().HoldAsync(Request(60m)))));

        Assert.Single(results, r => r.Success);
        Assert.Equal(new WalletBalance(40m, 60m), await Balance(_customer.WalletId));
    }

    [Fact]
    public async Task Five_attempts_within_one_minute_trigger_a_persistent_ten_minute_block()
    {
        await SeedAsync(1000m);

        for (var i = 0; i < 4; i++)
        {
            Assert.True((await Service().HoldAsync(Request(5m))).Success);
        }

        var blocked = await Service().HoldAsync(Request(5m));
        Assert.Equal("velocity limit exceeded", blocked.RejectionReason);
        Assert.Equal("payment attempts temporarily blocked", (await Service().HoldAsync(Request(5m))).RejectionReason);

        await using (var db = Db())
        {
            Assert.Equal(_clock.GetUtcNow().UtcDateTime.AddMinutes(10),
                (await db.FraudVelocityStates.SingleAsync()).BlockedUntil);
        }

        _clock.Advance(TimeSpan.FromMinutes(11));
        Assert.True((await Service().HoldAsync(Request(5m))).Success);
    }

    [Fact]
    public async Task Top_up_and_hold_are_written_to_the_audit_log_once()
    {
        await SeedAsync(100m);
        await Service().TopUpAsync(_customer.WalletId, 100m, "seed");
        Assert.Equal(new WalletBalance(100m, 0m), await Balance(_customer.WalletId));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Service().TopUpAsync(_customer.WalletId, 101m, "seed"));

        var request = Request(10m);

        Assert.True((await Service().HoldAsync(request)).Success);
        Assert.True((await Service().HoldAsync(request)).Success);

        await using var db = Db();
        Assert.Equal(1, await db.AuditLogs.CountAsync(x => x.Action == "WALLET_TOPPED_UP"));
        Assert.Equal(1, await db.AuditLogs.CountAsync(x => x.Action == "PAYMENT_HELD"));
        Assert.Equal(2, await db.Transactions.CountAsync());
    }

    [Fact]
    public void Finance_sql_migrations_are_embedded_for_discovery()
    {
        var resources = typeof(FinanceModule).Assembly.GetManifestResourceNames();

        Assert.Contains("PayLink.Api.Modules.Finance.Migrations.V001__create_finance_tables.sql", resources);
        Assert.Contains("PayLink.Api.Modules.Finance.Migrations.V002__fraud_velocity_and_audit.sql", resources);
    }

    [Fact]
    public void Fee_strategies_follow_the_requirements()
    {
        var tiers = new[] { new FeeTier { UpToAmount = 200m, Fee = 2m }, new FeeTier { Fee = 4m } };

        Assert.Equal(2.50m, new FixedFeeStrategy(2.50m).Calculate(350m));
        Assert.Equal(1.00m, new PercentageFeeStrategy(0.015m, 1m).Calculate(40m));
        Assert.Equal(1.50m, new PercentageFeeStrategy(0.015m, 1m).Calculate(100m));
        Assert.Equal(2m, new TieredFeeStrategy(tiers).Calculate(200m));
        Assert.Equal(4m, new TieredFeeStrategy(tiers).Calculate(200.01m));
        Assert.Equal(0m, new PromotionalFeeStrategy().Calculate(250m));
    }
}
