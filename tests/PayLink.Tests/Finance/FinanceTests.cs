using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PayLink.Api.Modules.Finance;
using PayLink.Contracts;

namespace PayLink.Tests.Finance;

public class FinanceTests
{
    private readonly string _database = Guid.NewGuid().ToString();
    private readonly Customer _customer = new() { Id = Guid.NewGuid(), WalletId = Guid.NewGuid() };
    private readonly Agent _agent = new() { Id = Guid.NewGuid(), WalletId = Guid.NewGuid() };

    private sealed class Monitor : IOptionsMonitor<FinanceOptions>
    {
        public FinanceOptions CurrentValue { get; } = new();
        public FinanceOptions Get(string? name) => CurrentValue;
        public IDisposable? OnChange(Action<FinanceOptions, string?> listener) => null;
    }

    private FinanceDbContext Db() =>
        new(new DbContextOptionsBuilder<FinanceDbContext>().UseInMemoryDatabase(_database).Options);

    private WalletService Service() => new(Db(), new Monitor(), TimeProvider.System);

    private async Task SeedAsync(decimal balance)
    {
        await using var db = Db();
        db.Wallets.AddRange(new Wallet { Id = _customer.WalletId }, new Wallet { Id = _agent.WalletId });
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

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1.001)]
    public async Task TopUp_rejects_invalid_amounts(double amount)
    {
        await Assert.ThrowsAsync<ArgumentException>(() =>
            Service().TopUpAsync(_customer.WalletId, (decimal)amount, "invalid"));
    }

    [Fact]
    public async Task TopUp_is_idempotent_for_the_same_key()
    {
        await SeedAsync(100m);

        await Service().TopUpAsync(_customer.WalletId, 25m, "top-up-1");
        await Service().TopUpAsync(_customer.WalletId, 25m, "top-up-1");

        Assert.Equal(new WalletBalance(125m, 0m), await Balance(_customer.WalletId));
    }

    [Fact]
    public async Task Hold_rejects_missing_and_blocked_accounts()
    {
        await SeedAsync(100m);
        await using var db = Db();
        var customer = await db.Customers.SingleAsync(c => c.Id == _customer.Id);
        customer.Status = AccountStatus.Blocked;
        await db.SaveChangesAsync();

        var blocked = await Service().HoldAsync(Request(10m));
        var missing = await Service().HoldAsync(Request(10m) with { CustomerId = Guid.NewGuid() });

        Assert.False(blocked.Success);
        Assert.False(missing.Success);
        Assert.Equal("account not found or blocked", blocked.RejectionReason);
        Assert.Equal("account not found or blocked", missing.RejectionReason);
    }

    [Fact]
    public async Task Hold_rejects_a_different_request_for_the_same_payment()
    {
        await SeedAsync(100m);
        var request = Request(10m);

        Assert.True((await Service().HoldAsync(request)).Success);
        var changed = request with { BillAmount = 11m };
        var result = await Service().HoldAsync(changed);

        Assert.False(result.Success);
        Assert.Equal("payment already processed", result.RejectionReason);
    }

    [Fact]
    public async Task Refund_completed_payment_restores_money_and_reverses_commission()
    {
        await SeedAsync(1000m);
        var request = Request(100m, 2.50m, _agent.Id);

        Assert.True((await Service().HoldAsync(request)).Success);
        await Service().CompleteAsync(request.PaymentId);
        await Service().RefundCompletedAsync(request.PaymentId, "customer request");

        Assert.Equal(new WalletBalance(1000m, 0m), await Balance(_customer.WalletId));
        Assert.Equal(0m, (await Balance(_agent.WalletId)).Available);

        await Service().RefundCompletedAsync(request.PaymentId, "duplicate");
    }

    [Fact]
    public async Task Refund_released_hold_is_a_noop_and_missing_hold_is_rejected()
    {
        await SeedAsync(100m);
        var request = Request(10m);
        var activeRequest = Request(10m);

        Assert.True((await Service().HoldAsync(request)).Success);
        await Service().ReleaseAsync(request.PaymentId, "biller refused");

        await Service().RefundCompletedAsync(request.PaymentId, "duplicate refund");
        Assert.True((await Service().HoldAsync(activeRequest)).Success);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Service().RefundCompletedAsync(activeRequest.PaymentId, "active hold"));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Service().RefundCompletedAsync(Guid.NewGuid(), "missing"));
    }
}
