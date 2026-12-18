using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PayLink.Infrastructure.Persistence;

namespace PayLink.Api.Modules.Finance;

// Mapping is kept here on purpose: PaymentDbContext loads every IEntityTypeConfiguration in this assembly.
public sealed class FinanceDbContext(DbContextOptions<FinanceDbContext> options) : DbContext(options)
{
    public DbSet<Wallet> Wallets => Set<Wallet>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Agent> Agents => Set<Agent>();
    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();
    public DbSet<FinancialTransaction> Transactions => Set<FinancialTransaction>();
    public DbSet<Hold> Holds => Set<Hold>();
    public DbSet<FraudVelocityState> FraudVelocityStates => Set<FraudVelocityState>();
    public DbSet<FraudPaymentAttempt> FraudPaymentAttempts => Set<FraudPaymentAttempt>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<FeeRule> FeeRules => Set<FeeRule>();
    public DbSet<FeeTier> FeeTiers => Set<FeeTier>();
    public DbSet<Promotion> Promotions => Set<Promotion>();
    public DbSet<CustomerCredential> CustomerCredentials => Set<CustomerCredential>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Wallet>(e =>
        {
            e.ToTable("wallets");
            e.Property(x => x.Type).HasConversion(new UpperSnakeEnumConverter<WalletType>());
            e.Property(x => x.Version).IsConcurrencyToken();
        });
        modelBuilder.Entity<Customer>(e =>
        {
            e.ToTable("customers");
            e.Property(x => x.VerificationLevel).HasConversion(new UpperSnakeEnumConverter<VerificationLevel>());
            e.Property(x => x.Status).HasConversion(new UpperSnakeEnumConverter<AccountStatus>());
            e.HasOne<Wallet>()
                .WithOne()
                .HasForeignKey<Customer>(x => x.WalletId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<Agent>(e =>
        {
            e.ToTable("agents");
            e.Property(x => x.Status).HasConversion(new UpperSnakeEnumConverter<AccountStatus>());
            e.HasOne<Wallet>()
                .WithOne()
                .HasForeignKey<Agent>(x => x.WalletId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<CustomerCredential>(e =>
        {
            e.ToTable("customer_credentials");
            e.HasKey(x => x.CustomerId);
            e.Property(x => x.Email).HasMaxLength(320).IsUnicode(false);
            e.Property(x => x.PasswordHash).HasMaxLength(88).IsUnicode(false);
            e.Property(x => x.PasswordSalt).HasMaxLength(44).IsUnicode(false);
            e.HasIndex(x => x.Email).IsUnique();
        });
        modelBuilder.Entity<LedgerEntry>(e =>
        {
            e.ToTable("ledger_entries");
            e.Property(x => x.Bucket).HasConversion(new UpperSnakeEnumConverter<Bucket>()).HasMaxLength(10);
            e.Property(x => x.EntryType).HasConversion(new UpperSnakeEnumConverter<EntryType>()).HasMaxLength(20);
            e.Property(x => x.Description).HasMaxLength(500);
            e.Property(x => x.OperationKey).HasMaxLength(200);
            e.HasIndex(x => x.OperationKey).IsUnique();
        });
        modelBuilder.Entity<FinancialTransaction>(e =>
        {
            e.ToTable("transactions");
            e.Property(x => x.Type).HasConversion(new UpperSnakeEnumConverter<FinancialTransactionType>());
            e.HasIndex(x => x.OperationKey).IsUnique();
        });
        modelBuilder.Entity<Hold>(e =>
        {
            e.ToTable("holds");
            e.Property(x => x.Status).HasConversion(new UpperSnakeEnumConverter<HoldStatus>());
            e.Property(x => x.Status).IsConcurrencyToken();
        });
        modelBuilder.Entity<FraudVelocityState>(e =>
        {
            e.ToTable("fraud_velocity_states");
            e.HasKey(x => x.CustomerId);
        });
        modelBuilder.Entity<FraudPaymentAttempt>(e =>
        {
            e.ToTable("fraud_payment_attempts");
            e.HasIndex(x => x.PaymentId).IsUnique();
            e.HasIndex(x => new { x.CustomerId, x.AttemptedAt });
        });
        modelBuilder.Entity<AuditLog>(e =>
        {
            e.ToTable("audit_logs");
            e.HasIndex(x => x.EventId).IsUnique();
            e.Property(x => x.Action).HasMaxLength(100);
            e.Property(x => x.EntityType).HasMaxLength(100);
            e.Property(x => x.Details).HasMaxLength(1000);
            e.Property(x => x.Reason).HasMaxLength(1000);
        });
        modelBuilder.Entity<FeeRule>(e =>
        {
            e.ToTable("fee_rules");
            e.Property(x => x.RuleType).HasConversion(new UpperSnakeEnumConverter<FeeRuleType>());
            e.HasMany(x => x.Tiers).WithOne().HasForeignKey(t => t.FeeRuleId);
        });
        modelBuilder.Entity<FeeTier>().ToTable("fee_tiers");
        modelBuilder.Entity<Promotion>().ToTable("promotions");

        foreach (var property in modelBuilder.Model.GetEntityTypes().SelectMany(t => t.GetProperties()))
        {
            property.SetColumnName(Regex.Replace(property.Name, "(?<!^)([A-Z])", "_$1").ToLowerInvariant());
            if (property.ClrType == typeof(decimal) || property.ClrType == typeof(decimal?))
            {
                property.SetPrecision(14);
                property.SetScale(property.Name == nameof(FeeRule.Rate) ? 4 : 2);
            }
        }

        foreach (var entity in modelBuilder.Model.GetEntityTypes())
        {
            var id = entity.FindProperty("Id");
            if (id is not null)
            {
                id.ValueGenerated = Microsoft.EntityFrameworkCore.Metadata.ValueGenerated.Never;
            }
        }
    }
}
