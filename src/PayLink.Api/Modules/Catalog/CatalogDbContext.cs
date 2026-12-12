using Microsoft.EntityFrameworkCore;
using PayLink.Api.Shared;
using PayLink.Contracts;

namespace PayLink.Api.Modules.Catalog;

public sealed class CatalogDbContext(DbContextOptions<CatalogDbContext> options) : DbContext(options)
{
    public DbSet<Biller> Billers => Set<Biller>();

    public DbSet<BillerService> BillerServices => Set<BillerService>();

    public DbSet<ServiceInputField> ServiceInputFields => Set<ServiceInputField>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Biller>(entity =>
        {
            entity.ToTable("billers");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(x => x.Code).HasColumnName("code").HasMaxLength(50).IsRequired();
            entity.Property(x => x.Name).HasColumnName("name").HasMaxLength(200).IsRequired();
            entity.Property(x => x.Protocol).HasColumnName("protocol").HasMaxLength(20)
                .HasConversion(new UpperSnakeEnumConverter<BillerProtocol>());
            entity.Property(x => x.BaseUrl).HasColumnName("base_url").HasMaxLength(500).IsRequired();
            entity.Property(x => x.TimeoutSeconds).HasColumnName("timeout_seconds");
            entity.Property(x => x.Active).HasColumnName("active");
            entity.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<BillerService>(entity =>
        {
            entity.ToTable("biller_services");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(x => x.BillerId).HasColumnName("biller_id");
            entity.Property(x => x.FeeRuleId).HasColumnName("fee_rule_id");
            entity.Property(x => x.Name).HasColumnName("name").HasMaxLength(200).IsRequired();
            entity.Property(x => x.Category).HasColumnName("category").HasMaxLength(20)
                .HasConversion(new UpperSnakeEnumConverter<ServiceCategory>());
            entity.Property(x => x.MinAmount).HasColumnName("min_amount").HasPrecision(14, 2);
            entity.Property(x => x.MaxAmount).HasColumnName("max_amount").HasPrecision(14, 2);
            entity.Property(x => x.SupportsInquiry).HasColumnName("supports_inquiry");
            entity.Property(x => x.Active).HasColumnName("active");

            entity.HasOne(x => x.Biller)
                .WithMany(x => x.Services)
                .HasForeignKey(x => x.BillerId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ServiceInputField>(entity =>
        {
            entity.ToTable("service_input_fields");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(x => x.ServiceId).HasColumnName("service_id");
            entity.Property(x => x.Name).HasColumnName("name").HasMaxLength(50).IsRequired();
            entity.Property(x => x.Label).HasColumnName("label").HasMaxLength(200).IsRequired();
            entity.Property(x => x.ValidationRegex).HasColumnName("validation_regex").HasMaxLength(500);
            entity.Property(x => x.Required).HasColumnName("required");

            entity.HasOne(x => x.Service)
                .WithMany(x => x.InputFields)
                .HasForeignKey(x => x.ServiceId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
