namespace PayLink.Api.Modules.Finance;

public enum WalletType { Customer, Agent, PaylinkFees }
public enum VerificationLevel { Basic, Verified }
public enum AccountStatus { Active, Blocked }
public enum Bucket { Available, Held }
public enum EntryType { TopUp, Hold, Charge, FeeIncome, Commission, Refund }
public enum HoldStatus { Active, Captured, Released }
public enum FinancialTransactionType { TopUp, Hold, Capture, Release }
public enum FeeRuleType { Fixed, Percentage, Tiered }

public sealed class Wallet
{
    public static readonly Guid PaylinkFeesId = Guid.Parse("D1000000-0000-0000-0000-000000000001");

    public Guid Id { get; set; }
    public WalletType Type { get; set; }

    /// <summary>Bumped on every debit, so two concurrent debits cannot both be saved.</summary>
    public int Version { get; set; }
}

public sealed class Customer
{
    public Guid Id { get; set; }
    public Guid WalletId { get; set; }
    public string FullName { get; set; } = "";
    public string Phone { get; set; } = "";
    public VerificationLevel VerificationLevel { get; set; }
    public AccountStatus Status { get; set; }
}

public sealed class Agent
{
    public Guid Id { get; set; }
    public Guid WalletId { get; set; }
    public string FullName { get; set; } = "";
    public string Phone { get; set; } = "";
    public AccountStatus Status { get; set; }
}

public sealed class CustomerCredential
{
    public Guid CustomerId { get; set; }
    public string Email { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string PasswordSalt { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

/// <summary>Append-only. Amount is signed: + credit, - debit.</summary>
public sealed class LedgerEntry
{
    public Guid Id { get; set; }
    public Guid WalletId { get; set; }
    public Guid? PaymentId { get; set; }
    public decimal Amount { get; set; }
    public Bucket Bucket { get; set; }
    public EntryType EntryType { get; set; }
    public string Description { get; set; } = "";
    public string OperationKey { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

public sealed class FinancialTransaction
{
    public Guid Id { get; set; }
    public Guid WalletId { get; set; }
    public Guid? PaymentId { get; set; }
    public FinancialTransactionType Type { get; set; }
    public decimal Amount { get; set; }
    public string OperationKey { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

public sealed class Hold
{
    public Guid Id { get; set; }
    public Guid WalletId { get; set; }
    public Guid PaymentId { get; set; }
    public Guid? AgentId { get; set; }
    public decimal BillAmount { get; set; }
    public decimal Fee { get; set; }
    public HoldStatus Status { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class FraudVelocityState
{
    public Guid CustomerId { get; set; }
    public DateTime? BlockedUntil { get; set; }
}

public sealed class FraudPaymentAttempt
{
    public Guid Id { get; set; }
    public Guid CustomerId { get; set; }
    public Guid WalletId { get; set; }
    public Guid PaymentId { get; set; }
    public Guid? AgentId { get; set; }
    public decimal BillAmount { get; set; }
    public decimal Fee { get; set; }
    public DateTime AttemptedAt { get; set; }
    public string? RejectionReason { get; set; }
}

public sealed class AuditLog
{
    public Guid Id { get; set; }
    public Guid EventId { get; set; }
    public Guid ActorId { get; set; }
    public DateTime OccurredAt { get; set; }
    public string Action { get; set; } = "";
    public string EntityType { get; set; } = "";
    public Guid EntityId { get; set; }
    public string Details { get; set; } = "";
    public string Reason { get; set; } = "";
}

public sealed class FeeRule
{
    public Guid Id { get; set; }
    public string Category { get; set; } = "";
    public FeeRuleType RuleType { get; set; }
    public decimal FixedFee { get; set; }
    public decimal Rate { get; set; }
    public decimal MinimumFee { get; set; }
    public List<FeeTier> Tiers { get; set; } = [];
}

public sealed class FeeTier
{
    public Guid Id { get; set; }
    public Guid FeeRuleId { get; set; }
    public decimal? UpToAmount { get; set; }
    public decimal Fee { get; set; }
}

public sealed class Promotion
{
    public Guid Id { get; set; }
    public Guid BillerId { get; set; }
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
}

/// <summary>Bound from the "Finance" configuration section; the defaults are the values in the requirements.</summary>
public sealed class FinanceOptions
{
    public decimal MinPayment { get; set; } = 5m;
    public decimal MaxPayment { get; set; } = 10_000m;
    public decimal BasicDailyLimit { get; set; } = 5_000m;
    public decimal VerifiedDailyLimit { get; set; } = 30_000m;
    public decimal CommissionRate { get; set; } = 0.40m;
}
