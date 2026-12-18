using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PayLink.Contracts;

namespace PayLink.Api.Modules.Finance;

public sealed class WalletService(
    FinanceDbContext db,
    IOptionsMonitor<FinanceOptions> options,
    TimeProvider clock,
    IEventBus? bus = null) : IWallet
{
    private static readonly ConcurrentDictionary<Guid, SemaphoreSlim> Locks = new();
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<WalletBalance> GetBalanceAsync(Guid walletId, CancellationToken ct = default)
    {
        var entries = db.LedgerEntries.Where(e => e.WalletId == walletId);
        var available = await entries.Where(e => e.Bucket == Bucket.Available).SumAsync(e => e.Amount, ct);
        var held = await entries.Where(e => e.Bucket == Bucket.Held).SumAsync(e => e.Amount, ct);
        return new WalletBalance(available, held);
    }

    public async Task TopUpAsync(Guid walletId, decimal amount, string idempotencyKey, CancellationToken ct = default, Guid actorId = default)
    {
        if (amount <= 0 || Money.Round(amount) != amount)
        {
            throw new ArgumentException("The amount must be positive with at most 2 decimals.", nameof(amount));
        }

        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > 100)
        {
            throw new ArgumentException("A valid idempotency key is required.", nameof(idempotencyKey));
        }

        var key = $"TOPUP:{walletId}:{idempotencyKey}";
        var audit = await LockedAsync(walletId, async () =>
        {
            var existing = await db.LedgerEntries.SingleOrDefaultAsync(e => e.OperationKey == key, ct);
            if (existing is not null)
            {
                if (existing.Amount != amount || existing.EntryType != EntryType.TopUp)
                {
                    throw new InvalidOperationException("The idempotency key was used with a different top-up.");
                }

                return (AdminActionPerformedEvent?)null;
            }

            var wallet = await db.Wallets.SingleAsync(w => w.Id == walletId, ct);
            wallet.Version++;
            Add(walletId, null, amount, Bucket.Available, EntryType.TopUp, "Wallet top-up", key);
            AddTransaction(walletId, null, FinancialTransactionType.TopUp, amount, key);
            var audit = CreateAudit(actorId, "WALLET_TOPPED_UP", "wallet", walletId,
                $"amount={amount}; key={idempotencyKey}", "Wallet top-up");
            db.AuditLogs.Add(ToAuditLog(audit));
            await db.SaveChangesAsync(ct);
            return (AdminActionPerformedEvent?)audit;
        }, ct);

        await PublishAuditAsync(audit, ct);
    }

    public async Task<HoldResult> HoldAsync(HoldRequest request, CancellationToken ct = default)
    {
        var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == request.CustomerId, ct);
        if (customer is null)
        {
            return new HoldResult(false, "account not found or blocked");
        }

        var transaction = await LockedAsync(customer.WalletId, async () =>
        {
            var currentCustomer = await db.Customers.AsNoTracking().SingleAsync(c => c.Id == customer.Id, ct);
            var existingAttempt = await db.FraudPaymentAttempts.AsNoTracking()
                .SingleOrDefaultAsync(x => x.PaymentId == request.PaymentId, ct);
            if (existingAttempt is not null)
            {
                var existingHold = await db.Holds.AsNoTracking().SingleOrDefaultAsync(h => h.PaymentId == request.PaymentId, ct);
                var sameRequest = existingAttempt.CustomerId == currentCustomer.Id
                    && existingAttempt.WalletId == customer.WalletId
                    && existingAttempt.BillAmount == request.BillAmount
                    && existingAttempt.Fee == request.Fee
                    && existingAttempt.AgentId == request.AgentId;
                if (!sameRequest)
                {
                    return (Result: new HoldResult(false, "payment id was reused with a different request"), Event: (AdminActionPerformedEvent?)null);
                }

                sameRequest = existingHold is not null && existingHold.BillAmount == request.BillAmount
                    && existingHold.Fee == request.Fee && existingHold.WalletId == customer.WalletId;
                return (Result: sameRequest && existingHold!.Status == HoldStatus.Active
                    ? new HoldResult(true)
                    : existingAttempt.RejectionReason is not null
                        ? new HoldResult(false, existingAttempt.RejectionReason)
                        : new HoldResult(false, "payment already processed"), Event: (AdminActionPerformedEvent?)null);
            }

            var wallet = await db.Wallets.SingleAsync(w => w.Id == customer.WalletId, ct);
            wallet.Version++;
            var attempt = new FraudPaymentAttempt
            {
                Id = Guid.NewGuid(),
                CustomerId = currentCustomer.Id,
                WalletId = customer.WalletId,
                PaymentId = request.PaymentId,
                AgentId = request.AgentId,
                BillAmount = request.BillAmount,
                Fee = request.Fee,
                AttemptedAt = Now
            };
            db.FraudPaymentAttempts.Add(attempt);

            var checks = new VelocityFraudCheck();
            checks.SetNext(new WalletStatusFraudCheck())
                .SetNext(new PaymentAmountFraudCheck())
                .SetNext(new DailyLimitFraudCheck())
                .SetNext(new AvailableBalanceFraudCheck());
            var context = new FraudCheckContext(db, currentCustomer, wallet, request, options.CurrentValue, Now);
            var rejection = await checks.CheckAsync(context, ct);
            if (rejection is not null)
            {
                attempt.RejectionReason = rejection;
                AdminActionPerformedEvent? fraudEvent = null;
                if (rejection is "velocity limit exceeded" or "payment attempts temporarily blocked")
                {
                    fraudEvent = CreateAudit(currentCustomer.Id, "FRAUD_BLOCKED", "customer", currentCustomer.Id,
                        $"payment={request.PaymentId}; blocked_until={context.BlockedUntil:O}", rejection);
                    db.AuditLogs.Add(ToAuditLog(fraudEvent));
                }

                await db.SaveChangesAsync(ct);
                return (Result: new HoldResult(false, rejection), Event: fraudEvent);
            }

            var total = request.BillAmount + request.Fee;
            db.Holds.Add(new Hold
            {
                Id = Guid.NewGuid(),
                WalletId = wallet.Id,
                PaymentId = request.PaymentId,
                AgentId = request.AgentId,
                BillAmount = request.BillAmount,
                Fee = request.Fee,
                Status = HoldStatus.Active,
                CreatedAt = context.Now,
            });
            Add(wallet.Id, request.PaymentId, -total, Bucket.Available, EntryType.Hold, "Payment hold", $"HOLD:{request.PaymentId}:OUT");
            Add(wallet.Id, request.PaymentId, total, Bucket.Held, EntryType.Hold, "Payment hold", $"HOLD:{request.PaymentId}:IN");
            AddTransaction(wallet.Id, request.PaymentId, FinancialTransactionType.Hold, total, $"HOLD:{request.PaymentId}");
            var audit = CreateAudit(currentCustomer.Id, "PAYMENT_HELD", "payment", request.PaymentId,
                $"bill_amount={request.BillAmount}; fee={request.Fee}", "Funds reserved for payment");
            db.AuditLogs.Add(ToAuditLog(audit));
            await db.SaveChangesAsync(ct);
            return (Result: new HoldResult(true), Event: (AdminActionPerformedEvent?)audit);
        }, ct);

        await PublishAuditAsync(transaction.Event, ct);
        return transaction.Result;
    }

    public Task CompleteAsync(Guid paymentId, CancellationToken ct = default) =>
        SettleAsync(paymentId, HoldStatus.Captured, "Payment completed", ct);

    public Task ReleaseAsync(Guid paymentId, string reason, CancellationToken ct = default) =>
        SettleAsync(paymentId, HoldStatus.Released, reason, ct);

    public async Task RefundAsync(Guid paymentId, decimal amount, string reason, CancellationToken ct = default)
    {
        if (amount <= 0 || Money.Round(amount) != amount)
            throw new ArgumentException("The refund amount must be positive with at most 2 decimals.", nameof(amount));

        var walletId = await db.Holds
            .Where(h => h.PaymentId == paymentId)
            .Select(h => (Guid?)h.WalletId)
            .FirstOrDefaultAsync(ct)
            ?? throw new InvalidOperationException($"No hold for payment {paymentId}.");

        await LockedAsync(walletId, async () =>
        {
            var hold = await db.Holds.SingleAsync(h => h.PaymentId == paymentId, ct);
            if (hold.Status != HoldStatus.Captured)
                throw new InvalidOperationException($"Refund requires a captured hold, but the hold is {hold.Status}.");

            var key = $"REFUND:{paymentId}:{amount}:IN";
            var existing = await db.LedgerEntries.SingleOrDefaultAsync(e => e.OperationKey == key, ct);
            if (existing is not null)
            {
                if (existing.Amount != amount)
                    throw new InvalidOperationException("The refund request was already used with a different amount.");
                return (AdminActionPerformedEvent?)null;
            }

            var refunded = await db.LedgerEntries
                .Where(e => e.PaymentId == paymentId && e.EntryType == EntryType.Refund)
                .SumAsync(e => e.Amount, ct);
            var alreadyRefunded = Math.Abs(refunded);
            var refundTotal = hold.BillAmount + hold.Fee;
            if (alreadyRefunded + amount > refundTotal)
                throw new ArgumentException("Refund amount exceeds the refundable payment total.", nameof(amount));

            Add(walletId, paymentId, amount, Bucket.Available, EntryType.Refund,
                reason, key);
            var audit = CreateAudit(Guid.Empty, "PAYMENT_REFUND", "payment", paymentId,
                $"amount={amount}", reason);
            db.AuditLogs.Add(ToAuditLog(audit));
            await db.SaveChangesAsync(ct);
            return (AdminActionPerformedEvent?)audit;
        }, ct);
    }

    private async Task SettleAsync(Guid paymentId, HoldStatus target, string reason, CancellationToken ct)
    {
        var walletId = await db.Holds.Where(h => h.PaymentId == paymentId).Select(h => (Guid?)h.WalletId).FirstOrDefaultAsync(ct)
            ?? throw new InvalidOperationException($"No hold for payment {paymentId}.");

        var audit = await LockedAsync(walletId, async () =>
        {
            var wallet = await db.Wallets.SingleAsync(w => w.Id == walletId, ct);
            var hold = await db.Holds.SingleAsync(h => h.PaymentId == paymentId, ct);
            if (hold.Status == target)
            {
                return (AdminActionPerformedEvent?)null;
            }

            if (hold.Status != HoldStatus.Active)
            {
                throw new InvalidOperationException($"The hold of payment {paymentId} is already {hold.Status}.");
            }

            wallet.Version++;
            var total = hold.BillAmount + hold.Fee;
            hold.Status = target;
            if (target == HoldStatus.Released)
            {
                Add(walletId, paymentId, -total, Bucket.Held, EntryType.Refund, reason, $"REFUND:{paymentId}:OUT");
                Add(walletId, paymentId, total, Bucket.Available, EntryType.Refund, reason, $"REFUND:{paymentId}:IN");
                AddTransaction(walletId, paymentId, FinancialTransactionType.Release, total, $"RELEASE:{paymentId}");
            }
            else
            {
                Add(walletId, paymentId, -total, Bucket.Held, EntryType.Charge, reason, $"CHARGE:{paymentId}");
                AddTransaction(walletId, paymentId, FinancialTransactionType.Capture, total, $"CAPTURE:{paymentId}");
                await AddFeeAndCommissionAsync(hold, ct);
            }

            var action = target == HoldStatus.Captured ? "PAYMENT_CAPTURED" : "PAYMENT_RELEASED";
            var auditEvent = CreateAudit(Guid.Empty, action, "payment", paymentId,
                $"amount={total}; status={target}", reason);
            db.AuditLogs.Add(ToAuditLog(auditEvent));
            await db.SaveChangesAsync(ct);
            return (AdminActionPerformedEvent?)auditEvent;
        }, ct);

        await PublishAuditAsync(audit, ct);
    }

    private async Task AddFeeAndCommissionAsync(Hold hold, CancellationToken ct)
    {
        if (hold.Fee <= 0)
        {
            return;
        }

        if (options.CurrentValue.CommissionRate is < 0 or > 1)
        {
            throw new InvalidOperationException("CommissionRate must be between 0 and 1.");
        }

        var feesWallet = await db.Wallets.SingleAsync(w => w.Id == Wallet.PaylinkFeesId, ct);
        feesWallet.Version++;
        Add(Wallet.PaylinkFeesId, hold.PaymentId, hold.Fee, Bucket.Available, EntryType.FeeIncome, "Service fee", $"FEE:{hold.PaymentId}");

        var agent = await db.Agents.AsNoTracking().FirstOrDefaultAsync(a => a.Id == hold.AgentId, ct);
        var commission = Money.Round(hold.Fee * options.CurrentValue.CommissionRate);
        if (agent is null || commission <= 0)
        {
            return;
        }

        var agentWallet = await db.Wallets.SingleAsync(w => w.Id == agent.WalletId, ct);
        agentWallet.Version++;
        Add(Wallet.PaylinkFeesId, hold.PaymentId, -commission, Bucket.Available, EntryType.Commission, "Agent commission", $"COMMISSION:{hold.PaymentId}:OUT");
        Add(agent.WalletId, hold.PaymentId, commission, Bucket.Available, EntryType.Commission, "Agent commission", $"COMMISSION:{hold.PaymentId}:IN");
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

    private void AddTransaction(Guid walletId, Guid? paymentId, FinancialTransactionType type, decimal amount, string key) =>
        db.Transactions.Add(new FinancialTransaction
        {
            Id = Guid.NewGuid(),
            WalletId = walletId,
            PaymentId = paymentId,
            Type = type,
            Amount = amount,
            OperationKey = key,
            CreatedAt = Now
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
                await using var transaction = db.Database.IsRelational()
                    ? await db.Database.BeginTransactionAsync(ct)
                    : null;
                try
                {
                    var result = await action();
                    if (transaction is not null)
                    {
                        await transaction.CommitAsync(ct);
                    }

                    return result;
                }
                catch (DbUpdateConcurrencyException) when (attempt < 5)
                {
                    if (transaction is not null)
                    {
                        await transaction.RollbackAsync(ct);
                    }
                }
            }
        }
        finally
        {
            gate.Release();
        }
    }

    private AdminActionPerformedEvent CreateAudit(Guid actorId, string action, string entityType, Guid entityId, string details, string reason) =>
        new(Guid.NewGuid(), Now, actorId, action, entityType, entityId, details, reason);

    private static AuditLog ToAuditLog(AdminActionPerformedEvent audit) =>
        new()
        {
            Id = Guid.NewGuid(),
            EventId = audit.EventId,
            ActorId = audit.ActorId,
            OccurredAt = audit.OccurredAt,
            Action = audit.Action,
            EntityType = audit.EntityType,
            EntityId = audit.EntityId,
            Details = audit.Details,
            Reason = audit.Reason
        };

    private async Task PublishAuditAsync(AdminActionPerformedEvent? audit, CancellationToken ct)
    {
        if (audit is not null && bus is not null)
        {
            await bus.PublishAsync(audit, ct);
        }
    }
}
