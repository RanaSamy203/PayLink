using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PayLink.Api.Modules.Payments.Domain;

namespace PayLink.Api.Modules.Payments.Infrastructure.Persistence;

public sealed class PaymentStatusChangeConfiguration : IEntityTypeConfiguration<PaymentStatusChange>
{
    public void Configure(EntityTypeBuilder<PaymentStatusChange> builder)
    {
        builder.ToTable("payment_status_changes", t =>
        {
            t.HasCheckConstraint("CK_payment_status_changes_to_status",
                PaymentStatusConverter.CheckConstraintSql(nameof(PaymentStatusChange.ToStatus)));
            t.HasCheckConstraint("CK_payment_status_changes_from_status",
                $"[{nameof(PaymentStatusChange.FromStatus)}] IS NULL OR " +
                PaymentStatusConverter.CheckConstraintSql(nameof(PaymentStatusChange.FromStatus)));
        });

        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();

        builder.Property(c => c.FromStatus)
            .HasConversion(new PaymentStatusConverter()).HasMaxLength(20);
        builder.Property(c => c.ToStatus)
            .HasConversion(new PaymentStatusConverter()).HasMaxLength(20).IsRequired();

        builder.Property(c => c.Event).IsRequired().HasMaxLength(100);
        builder.Property(c => c.Reason).HasMaxLength(500);
        builder.Property(c => c.ChangedAt).IsRequired();

        builder.HasIndex(c => new { c.PaymentId, c.ChangedAt });
    }
}