using Microsoft.EntityFrameworkCore;
using PayLink.Contracts;

namespace PayLink.Api.Modules.Finance;

/// <summary>Strategy pattern: one class per way of pricing a payment.</summary>
public interface IFeeStrategy
{
    decimal Calculate(decimal amount);
}

public sealed class FixedFeeStrategy(decimal fee) : IFeeStrategy
{
    public decimal Calculate(decimal amount) => fee;
}

public sealed class PercentageFeeStrategy(decimal rate, decimal minimum) : IFeeStrategy
{
    public decimal Calculate(decimal amount) => Math.Max(Money.Round(amount * rate), minimum);
}

public sealed class TieredFeeStrategy(IEnumerable<FeeTier> tiers) : IFeeStrategy
{
    public decimal Calculate(decimal amount) => tiers
        .OrderBy(t => t.UpToAmount ?? decimal.MaxValue)
        .First(t => t.UpToAmount is null || amount <= t.UpToAmount)
        .Fee;
}

public sealed class PromotionalFeeStrategy : IFeeStrategy
{
    public decimal Calculate(decimal amount) => 0m;
}

public static class Money
{
    public static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}

public sealed class FeeCalculator(FinanceDbContext db, TimeProvider clock) : IFeeCalculator
{
    public async Task<decimal> CalculateAsync(BillerServiceInfo service, decimal amount, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        if (await db.Promotions.AnyAsync(p => p.BillerId == service.BillerId && p.StartsAt <= now && now <= p.EndsAt, ct))
        {
            return new PromotionalFeeStrategy().Calculate(amount);
        }

        // The service's own rule wins; otherwise the default rule of its category.
        var category = service.Category.ToString().ToUpperInvariant();
        var rules = db.FeeRules.AsNoTracking().Include(r => r.Tiers);
        var rule = await rules.FirstOrDefaultAsync(r => r.Id == service.FeeRuleId, ct)
            ?? await rules.FirstOrDefaultAsync(r => r.Category == category, ct)
            ?? throw new InvalidOperationException($"No fee rule for category {category}.");

        return StrategyFor(rule).Calculate(amount);
    }

    public static IFeeStrategy StrategyFor(FeeRule rule) => rule.RuleType switch
    {
        FeeRuleType.Fixed => new FixedFeeStrategy(rule.FixedFee),
        FeeRuleType.Percentage => new PercentageFeeStrategy(rule.Rate, rule.MinimumFee),
        FeeRuleType.Tiered => new TieredFeeStrategy(rule.Tiers),
        _ => throw new InvalidOperationException($"Unknown fee rule type {rule.RuleType}."),
    };
}
