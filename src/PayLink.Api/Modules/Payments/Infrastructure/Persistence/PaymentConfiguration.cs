using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PayLink.Api.Modules.Payments.Domain;

namespace PayLink.Api.Modules.Payments.Infrastructure.Persistence;

public sealed class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> builder)
    {
        builder.ToTable("payments", t =>
            t.HasCheckConstraint("CK_payments_status",
                PaymentStatusConverter.CheckConstraintSql(nameof(Payment.Status))));

        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();

        builder.Property(p => p.Reference).IsRequired().HasMaxLength(64);
        builder.HasIndex(p => p.Reference).IsUnique();

        builder.Property(p => p.IdempotencyKey).IsRequired().HasMaxLength(128);
        builder.HasIndex(p => new { p.CustomerId, p.IdempotencyKey }).IsUnique();

        builder.Property(p => p.RequestHash).IsRequired().HasMaxLength(128);
        builder.Property(p => p.BillAccountRef).IsRequired().HasMaxLength(128);
        builder.Property(p => p.BillerReference).HasMaxLength(128);
        builder.Property(p => p.FailureReason).HasMaxLength(500);

        builder.Property(p => p.Amount).HasColumnType("decimal(14,2)");
        builder.Property(p => p.Fee).HasColumnType("decimal(14,2)");
        builder.Property(p => p.Total).HasColumnType("decimal(14,2)");

        builder.Property(p => p.Status)
            .HasConversion(new PaymentStatusConverter())
            .HasMaxLength(20)
            .IsRequired();

        builder.HasMany(p => p.StatusChanges)
            .WithOne()
            .HasForeignKey(c => c.PaymentId)
            .IsRequired()
            .OnDelete(DeleteBehavior.Restrict);

        builder.Navigation(p => p.StatusChanges)
            .UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}