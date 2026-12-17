using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PayLink.Contracts;

namespace PayLink.Api.Modules.Finance;

public sealed class FraudCheckContext(
    FinanceDbContext db,
    Customer customer,
    Wallet wallet,
    HoldRequest request,
    FinanceOptions options,
    DateTime now)
{
    public FinanceDbContext Db { get; } = db;
    public Customer Customer { get; } = customer;
    public Wallet Wallet { get; } = wallet;
    public HoldRequest Request { get; } = request;
    public FinanceOptions Options { get; } = options;
    public DateTime Now { get; } = now;
    public DateTime? BlockedUntil { get; set; }
}

public abstract class FraudCheck
{
    private FraudCheck? _next;

    public FraudCheck SetNext(FraudCheck next)
    {
        _next = next;
        return next;
    }

    public async Task<string?> CheckAsync(FraudCheckContext context, CancellationToken ct)
    {
        var rejection = await CheckCurrentAsync(context, ct);
        return rejection ?? (_next is null ? null : await _next.CheckAsync(context, ct));
    }

    protected abstract Task<string?> CheckCurrentAsync(FraudCheckContext context, CancellationToken ct);
}

public sealed class DailyLimitFraudCheck : FraudCheck
{
    protected override async Task<string?> CheckCurrentAsync(FraudCheckContext context, CancellationToken ct)
    {
        var cairo = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");
        var today = TimeZoneInfo.ConvertTimeFromUtc(context.Now, cairo).Date;
        var from = TimeZoneInfo.ConvertTimeToUtc(today.AddHours(1), cairo).AddHours(-1);
        var paidToday = await context.Db.Holds
            .Where(h => h.WalletId == context.Wallet.Id && h.Status != HoldStatus.Released && h.CreatedAt >= from)
            .SumAsync(h => h.BillAmount, ct);
        var dailyLimit = context.Customer.VerificationLevel == VerificationLevel.Verified
            ? context.Options.VerifiedDailyLimit
            : context.Options.BasicDailyLimit;

        return paidToday + context.Request.BillAmount > dailyLimit ? "daily limit exceeded" : null;
    }
}

public sealed class VelocityFraudCheck : FraudCheck
{
    protected override async Task<string?> CheckCurrentAsync(FraudCheckContext context, CancellationToken ct)
    {
        var state = await context.Db.FraudVelocityStates
            .SingleOrDefaultAsync(x => x.CustomerId == context.Customer.Id, ct);
        if (state is null)
        {
            state = new FraudVelocityState { CustomerId = context.Customer.Id };
            context.Db.FraudVelocityStates.Add(state);
        }

        if (state.BlockedUntil is { } blockedUntil && blockedUntil > context.Now)
        {
            context.BlockedUntil = blockedUntil;
            return "payment attempts temporarily blocked";
        }

        if (state.BlockedUntil is not null)
        {
            state.BlockedUntil = null;
        }

        var recentAttempts = await context.Db.FraudPaymentAttempts
            .CountAsync(x => x.CustomerId == context.Customer.Id && x.AttemptedAt > context.Now.AddSeconds(-60), ct);
        if (recentAttempts + 1 < 5)
        {
            return null;
        }

        state.BlockedUntil = context.Now.AddMinutes(10);
        context.BlockedUntil = state.BlockedUntil;
        return "velocity limit exceeded";
    }
}

public sealed class WalletStatusFraudCheck : FraudCheck
{
    protected override Task<string?> CheckCurrentAsync(FraudCheckContext context, CancellationToken ct) =>
        Task.FromResult<string?>(context.Customer.Status == AccountStatus.Active ? null : "account not found or blocked");
}

public sealed class PaymentAmountFraudCheck : FraudCheck
{
    protected override Task<string?> CheckCurrentAsync(FraudCheckContext context, CancellationToken ct)
    {
        var request = context.Request;
        if (Money.Round(request.BillAmount) != request.BillAmount || Money.Round(request.Fee) != request.Fee)
        {
            return Task.FromResult<string?>("amount must have at most 2 decimals");
        }

        if (request.Fee < 0 || request.BillAmount < context.Options.MinPayment)
        {
            return Task.FromResult<string?>("below minimum");
        }

        if (request.BillAmount > context.Options.MaxPayment)
        {
            return Task.FromResult<string?>("above maximum single payment");
        }

        return Task.FromResult<string?>(null);
    }
}

public sealed class AvailableBalanceFraudCheck : FraudCheck
{
    protected override async Task<string?> CheckCurrentAsync(FraudCheckContext context, CancellationToken ct)
    {
        var request = context.Request;
        var entries = context.Db.LedgerEntries.Where(e => e.WalletId == context.Wallet.Id && e.Bucket == Bucket.Available);
        var available = await entries.SumAsync(e => e.Amount, ct);
        return available < request.BillAmount + request.Fee ? "insufficient funds" : null;
    }
}
