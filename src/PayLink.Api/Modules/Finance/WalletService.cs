using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PayLink.Contracts;

namespace PayLink.Api.Modules.Finance;

public sealed class WalletService(FinanceDbContext db, IOptionsMonitor<FinanceOptions> options, TimeProvider clock) : IWallet
{
    // Serializes debits inside one process; Wallet.Version protects against other processes.
    private static readonly ConcurrentDictionary<Guid, SemaphoreSlim> Locks = new();

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<WalletBalance> GetBalanceAsync(Guid walletId, CancellationToken ct = default)
    {
        var entries = db.LedgerEntries.Where(e => e.WalletId == walletId);
        var available = await entries.Where(e => e.Bucket == Bucket.Available).SumAsync(e => e.Amount, ct);
        var held = await entries.Where(e => e.Bucket == Bucket.Held).SumAsync(e => e.Amount, ct);
        return new WalletBalance(available, held);
    }

    public async Task TopUpAsync(Guid walletId, decimal amount, string idempotencyKey, CancellationToken ct = default)
    {
        if (amount <= 0 || Money.Round(amount) != amount)
        {
            throw new ArgumentException("The amount must be positive with at most 2 decimals.", nameof(amount));
        }

        var key = $"TOPUP:{walletId}:{idempotencyKey}";
        await LockedAsync(walletId, async () =>
        {
            if (!await db.LedgerEntries.AnyAsync(e => e.OperationKey == key, ct))
            {
                Add(walletId, null, amount, Bucket.Available, EntryType.TopUp, "Wallet top-up", key);
                await db.SaveChangesAsync(ct);
            }

            return true;
        }, ct);
    }

    public async Task<HoldResult> HoldAsync(HoldRequest request, CancellationToken ct = default)
    {
        var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == request.CustomerId, ct);
        if (customer is null || customer.Status != AccountStatus.Active)
        {
            return new HoldResult(false, "account not found or blocked");
        }

        return await LockedAsync(customer.WalletId, async () =>
        {
            var existing = await db.Holds.FirstOrDefaultAsync(h => h.PaymentId == request.PaymentId, ct);
            if (existing is not null)
            {
                var same = existing.Status == HoldStatus.Active && existing.WalletId == customer.WalletId
                    && existing.BillAmount == request.BillAmount && existing.Fee == request.Fee;
                return same ? new HoldResult(true) : new HoldResult(false, "payment already processed");
            }

            var wallet = await db.Wallets.SingleAsync(w => w.Id == customer.WalletId, ct);
            var rejection = await CheckAsync(customer, request, ct);
            if (rejection is not null)
            {
                return new HoldResult(false, rejection);
            }

            var total = request.BillAmount + request.Fee;
            wallet.Version++;
            db.Holds.Add(new Hold
            {
                Id = Guid.NewGuid(),
                WalletId = wallet.Id,
                PaymentId = request.PaymentId,
                AgentId = request.AgentId,
                BillAmount = request.BillAmount,
                Fee = request.Fee,
                Status = HoldStatus.Active,
                CreatedAt = Now,
            });
            Add(wallet.Id, request.PaymentId, -total, Bucket.Available, EntryType.Hold, "Payment hold", $"HOLD:{request.PaymentId}:OUT");
            Add(wallet.Id, request.PaymentId, total, Bucket.Held, EntryType.Hold, "Payment hold", $"HOLD:{request.PaymentId}:IN");
            await db.SaveChangesAsync(ct);
            return new HoldResult(true);
        }, ct);
    }

    public Task CompleteAsync(Guid paymentId, CancellationToken ct = default) =>
        SettleAsync(paymentId, HoldStatus.Captured, "Payment completed", ct);

    public Task ReleaseAsync(Guid paymentId, string reason, CancellationToken ct = default) =>
        SettleAsync(paymentId, HoldStatus.Released, reason, ct);

    public async Task RefundCompletedAsync(Guid paymentId, string reason, CancellationToken ct = default)
    {
        var walletId = await db.Holds.Where(h => h.PaymentId == paymentId).Select(h => (Guid?)h.WalletId).FirstOrDefaultAsync(ct)
            ?? throw new InvalidOperationException($"No hold for payment {paymentId}.");

        await LockedAsync(walletId, async () =>
        {
            var wallet = await db.Wallets.SingleAsync(w => w.Id == walletId, ct);
            var hold = await db.Holds.SingleAsync(h => h.PaymentId == paymentId, ct);
            if (hold.Status == HoldStatus.Released)
                return true;
            if (hold.Status != HoldStatus.Captured)
                throw new InvalidOperationException($"Only captured payments can be refunded; hold is {hold.Status}.");

            var total = hold.BillAmount + hold.Fee;
            wallet.Version++;
            hold.Status = HoldStatus.Released;

            Add(walletId, paymentId, total, Bucket.Available, EntryType.Refund, reason, $"REFUND_COMPLETED:{paymentId}:IN");

            if (hold.Fee > 0)
            {
                Add(Wallet.PaylinkFeesId, paymentId, -hold.Fee, Bucket.Available, EntryType.Refund, "Reverse service fee", $"REFUND_COMPLETED:{paymentId}:FEE");
                var agent = await db.Agents.AsNoTracking().FirstOrDefaultAsync(a => a.Id == hold.AgentId, ct);
                var commission = Money.Round(hold.Fee * options.CurrentValue.CommissionRate);
                if (agent is not null && commission > 0)
                {
                    Add(Wallet.PaylinkFeesId, paymentId, commission, Bucket.Available, EntryType.Refund, "Reverse agent commission", $"REFUND_COMPLETED:{paymentId}:COMMISSION_FEE");
                    Add(agent.WalletId, paymentId, -commission, Bucket.Available, EntryType.Refund, "Reverse agent commission", $"REFUND_COMPLETED:{paymentId}:COMMISSION_OUT");
                }
            }

            await db.SaveChangesAsync(ct);
            return true;
        }, ct);
    }

    private async Task SettleAsync(Guid paymentId, HoldStatus target, string reason, CancellationToken ct)
    {
        var walletId = await db.Holds.Where(h => h.PaymentId == paymentId).Select(h => (Guid?)h.WalletId).FirstOrDefaultAsync(ct)
            ?? throw new InvalidOperationException($"No hold for payment {paymentId}.");

        await LockedAsync(walletId, async () =>
        {
            var wallet = await db.Wallets.SingleAsync(w => w.Id == walletId, ct);
            var hold = await db.Holds.SingleAsync(h => h.PaymentId == paymentId, ct);
            if (hold.Status == target)
            {
                return true;
            }

            if (hold.Status != HoldStatus.Active)
            {
                throw new InvalidOperationException($"The hold of payment {paymentId} is already {hold.Status}.");
            }

            var total = hold.BillAmount + hold.Fee;
            wallet.Version++;
            hold.Status = target;

            if (target == HoldStatus.Released)
            {
                Add(walletId, paymentId, -total, Bucket.Held, EntryType.Refund, reason, $"REFUND:{paymentId}:OUT");
                Add(walletId, paymentId, total, Bucket.Available, EntryType.Refund, reason, $"REFUND:{paymentId}:IN");
            }
            else
            {
                Add(walletId, paymentId, -total, Bucket.Held, EntryType.Charge, reason, $"CHARGE:{paymentId}");
                await AddFeeAndCommissionAsync(hold, ct);
            }

            await db.SaveChangesAsync(ct);
            return true;
        }, ct);
    }

    private async Task AddFeeAndCommissionAsync(Hold hold, CancellationToken ct)
    {
        if (hold.Fee <= 0)
        {
            return;
        }

        Add(Wallet.PaylinkFeesId, hold.PaymentId, hold.Fee, Bucket.Available, EntryType.FeeIncome, "Service fee", $"FEE:{hold.PaymentId}");

        var agent = await db.Agents.AsNoTracking().FirstOrDefaultAsync(a => a.Id == hold.AgentId, ct);
        var commission = Money.Round(hold.Fee * options.CurrentValue.CommissionRate);
        if (agent is null || commission <= 0)
        {
            return;
        }

        Add(Wallet.PaylinkFeesId, hold.PaymentId, -commission, Bucket.Available, EntryType.Commission, "Agent commission", $"COMMISSION:{hold.PaymentId}:OUT");
        Add(agent.WalletId, hold.PaymentId, commission, Bucket.Available, EntryType.Commission, "Agent commission", $"COMMISSION:{hold.PaymentId}:IN");
    }

    /// <summary>Limits apply to the bill amount; the day is the Cairo calendar day; released payments do not count.</summary>
    private async Task<string?> CheckAsync(Customer customer, HoldRequest request, CancellationToken ct)
    {
        var limits = options.CurrentValue;
        if (request.Fee < 0 || request.BillAmount < limits.MinPayment)
        {
            return "below minimum";
        }

        if (request.BillAmount > limits.MaxPayment)
        {
            return "above maximum single payment";
        }

        var cairo = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");
        var today = TimeZoneInfo.ConvertTimeFromUtc(Now, cairo).Date;
        var from = TimeZoneInfo.ConvertTimeToUtc(today.AddHours(1), cairo).AddHours(-1); // safe when DST skips midnight
        var paidToday = await db.Holds
            .Where(h => h.WalletId == customer.WalletId && h.Status != HoldStatus.Released && h.CreatedAt >= from)
            .SumAsync(h => h.BillAmount, ct);
        var daily = customer.VerificationLevel == VerificationLevel.Verified ? limits.VerifiedDailyLimit : limits.BasicDailyLimit;
        if (paidToday + request.BillAmount > daily)
        {
            return "daily limit exceeded";
        }

        var balance = await GetBalanceAsync(customer.WalletId, ct);
        return balance.Available < request.BillAmount + request.Fee ? "insufficient funds" : null;
    }

    private void Add(Guid walletId, Guid? paymentId, decimal amount, Bucket bucket, EntryType type, string description, string key) =>
        db.LedgerEntries.Add(new LedgerEntry
        {
            Id = Guid.NewGuid(),
            WalletId = walletId,
            PaymentId = paymentId,
            Amount = amount,
            Bucket = bucket,
            EntryType = type,
            Description = description,
            OperationKey = key,
            CreatedAt = Now,
        });

    private async Task<T> LockedAsync<T>(Guid walletId, Func<Task<T>> action, CancellationToken ct)
    {
        var gate = Locks.GetOrAdd(walletId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            for (var attempt = 1; ; attempt++)
            {
                db.ChangeTracker.Clear();
                try
                {
                    return await action();
                }
                catch (DbUpdateConcurrencyException) when (attempt < 5)
                {
                    // Another process changed the wallet: read again and retry.
                }
            }
        }
        finally
        {
            gate.Release();
        }
    }
}
