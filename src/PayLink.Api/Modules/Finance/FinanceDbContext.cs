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
    public DbSet<Hold> Holds => Set<Hold>();
    public DbSet<FeeRule> FeeRules => Set<FeeRule>();
    public DbSet<FeeTier> FeeTiers => Set<FeeTier>();
    public DbSet<Promotion> Promotions => Set<Promotion>();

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
        });
        modelBuilder.Entity<Agent>(e =>
        {
            e.ToTable("agents");
            e.Property(x => x.Status).HasConversion(new UpperSnakeEnumConverter<AccountStatus>());
        });
        modelBuilder.Entity<LedgerEntry>(e =>
        {
            e.ToTable("ledger_entries");
            e.Property(x => x.Bucket).HasConversion(new UpperSnakeEnumConverter<Bucket>());
            e.Property(x => x.EntryType).HasConversion(new UpperSnakeEnumConverter<EntryType>());
        });
        modelBuilder.Entity<Hold>(e =>
        {
            e.ToTable("holds");
            e.Property(x => x.Status).HasConversion(new UpperSnakeEnumConverter<HoldStatus>());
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
            entity.FindProperty("Id")!.ValueGenerated = Microsoft.EntityFrameworkCore.Metadata.ValueGenerated.Never;
        }
    }
}
