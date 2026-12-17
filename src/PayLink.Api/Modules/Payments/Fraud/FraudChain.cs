using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PayLink.Api.Modules.Payments.Domain;
using PayLink.Api.Modules.Payments.Infrastructure.Persistence;
using PayLink.Contracts;

namespace PayLink.Api.Modules.Payments.Fraud;

public sealed record FraudContext(Guid CustomerId, decimal Amount, BillerServiceInfo Service);
public sealed record FraudResult(bool Approved, string? Reason = null);

public abstract class FraudRule
{
    protected FraudRule? Next;
    public FraudRule SetNext(FraudRule next) { Next = next; return next; }
    public abstract Task<FraudResult> HandleAsync(FraudContext context, CancellationToken ct);
}

public sealed class BlockedAccountRule(PaymentDbContext db, TimeProvider clock) : FraudRule
{
    public override async Task<FraudResult> HandleAsync(FraudContext context, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var blocked = await db.AccountBlocks.AnyAsync(b => b.CustomerId == context.CustomerId &&
            (b.BlockedUntil == null || b.BlockedUntil > now), ct);
        if (blocked)
            return new FraudResult(false, "Your account is blocked. Please contact support.");
        return Next is null ? new FraudResult(true) : await Next.HandleAsync(context, ct);
    }
}

public sealed class ServiceAmountRule : FraudRule
{
    public override Task<FraudResult> HandleAsync(FraudContext context, CancellationToken ct)
    {
        if (context.Amount < context.Service.MinAmount || context.Amount > context.Service.MaxAmount)
            return Task.FromResult(new FraudResult(false, "The bill amount is outside the service limits."));
        return Next is null
            ? Task.FromResult(new FraudResult(true))
            : Next.HandleAsync(context, ct);
    }
}

public sealed class VelocityRule(
    PaymentDbContext db,
    IOptions<PaymentOptions> options,
    TimeProvider clock) : FraudRule
{
    public override async Task<FraudResult> HandleAsync(FraudContext context, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var windowStart = now.AddSeconds(-options.Value.VelocityWindowSeconds);
        var recent = await db.Payments.CountAsync(p => p.CustomerId == context.CustomerId &&
            p.CreatedAt >= windowStart, ct);
        // The current payment is included by testing recent >= configured maximum.
        if (recent >= options.Value.VelocityMaxPayments)
        {
            db.AccountBlocks.Add(new AccountBlock
            {
                Id = Guid.NewGuid(),
                CustomerId = context.CustomerId,
                BlockedUntil = now.AddMinutes(options.Value.VelocityBlockMinutes),
                Reason = "Velocity limit exceeded.",
                Kind = "VELOCITY",
                CreatedAt = now
            });
            await db.SaveChangesAsync(ct);
            return new FraudResult(false, "Velocity limit exceeded.");
        }
        return Next is null ? new FraudResult(true) : await Next.HandleAsync(context, ct);
    }
}

public sealed class FraudChain
{
    private readonly FraudRule _first;
    public FraudChain(FraudRule first) => _first = first;
    public Task<FraudResult> HandleAsync(FraudContext context, CancellationToken ct = default) =>
        _first.HandleAsync(context, ct);
}

public sealed class FraudChainFactory(PaymentDbContext db, IOptions<PaymentOptions> options, TimeProvider clock)
{
    public FraudChain Create()
    {
        var blocked = new BlockedAccountRule(db, clock);
        var amount = new ServiceAmountRule();
        var velocity = new VelocityRule(db, options, clock);
        blocked.SetNext(amount);
        amount.SetNext(velocity);
        return new FraudChain(blocked);
    }
}
