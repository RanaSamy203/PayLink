using Microsoft.EntityFrameworkCore;
using PayLink.Infrastructure.Persistence;
using PayLink.Reconciliation.Domain;

namespace PayLink.Reconciliation.Persistence;

public sealed class ReconciliationDbContext(DbContextOptions<ReconciliationDbContext> options) : DbContext(options)
{
    public DbSet<PaymentSnapshot> PaymentSnapshots => Set<PaymentSnapshot>();

    public DbSet<SettlementFile> SettlementFiles => Set<SettlementFile>();

    public DbSet<SettlementRecord> SettlementRecords => Set<SettlementRecord>();

    public DbSet<ReconciliationReport> Reports => Set<ReconciliationReport>();

    public DbSet<ReconciliationDifference> Differences => Set<ReconciliationDifference>();

    public DbSet<ProcessedEvent> ProcessedEvents => Set<ProcessedEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PaymentSnapshot>(entity =>
        {
            entity.ToTable("reconciliation_payments");
            entity.HasKey(x => x.Reference);
            entity.Property(x => x.Reference).HasColumnName("reference").HasMaxLength(100);
            entity.Property(x => x.BillerCode).HasColumnName("biller_code").HasMaxLength(50).IsRequired();
            entity.Property(x => x.Amount).HasColumnName("amount").HasPrecision(14, 2);
            entity.Property(x => x.Status).HasColumnName("status").HasMaxLength(20)
                .HasConversion(new UpperSnakeEnumConverter<SnapshotStatus>());
            entity.Property(x => x.PaymentDate).HasColumnName("payment_date");
            entity.Property(x => x.LastEventAt).HasColumnName("last_event_at");
        });

        modelBuilder.Entity<SettlementFile>(entity =>
        {
            entity.ToTable("settlement_files");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(x => x.BillerCode).HasColumnName("biller_code").HasMaxLength(50).IsRequired();
            entity.Property(x => x.SettlementDate).HasColumnName("settlement_date");
            entity.Property(x => x.FileName).HasColumnName("file_name").HasMaxLength(260).IsRequired();
            entity.Property(x => x.ReceivedAt).HasColumnName("received_at");
            entity.HasIndex(x => new { x.BillerCode, x.SettlementDate }).IsUnique();
        });

        modelBuilder.Entity<SettlementRecord>(entity =>
        {
            entity.ToTable("settlement_records");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(x => x.SettlementFileId).HasColumnName("settlement_file_id");
            entity.Property(x => x.PaymentReference).HasColumnName("payment_reference").HasMaxLength(100).IsRequired();
            entity.Property(x => x.Amount).HasColumnName("amount").HasPrecision(14, 2);
            entity.Property(x => x.BillerStatus).HasColumnName("biller_status").HasMaxLength(20)
                .HasConversion(new UpperSnakeEnumConverter<SettlementStatus>());
            entity.Property(x => x.TransactionDate).HasColumnName("transaction_date");
            entity.HasOne<SettlementFile>().WithMany(f => f.Records).HasForeignKey(x => x.SettlementFileId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ReconciliationReport>(entity =>
        {
            entity.ToTable("reconciliation_reports");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(x => x.SettlementFileId).HasColumnName("settlement_file_id");
            entity.Property(x => x.ReportDate).HasColumnName("report_date");
            entity.Property(x => x.Status).HasColumnName("status").HasMaxLength(20)
                .HasConversion(new UpperSnakeEnumConverter<ReportStatus>());
            entity.Property(x => x.MatchedCount).HasColumnName("matched_count");
            entity.Property(x => x.DifferenceCount).HasColumnName("difference_count");
            entity.Property(x => x.ErrorMessage).HasColumnName("error_message").HasMaxLength(500);
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
            entity.HasOne<SettlementFile>().WithOne(f => f.Report).HasForeignKey<ReconciliationReport>(x => x.SettlementFileId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ReconciliationDifference>(entity =>
        {
            entity.ToTable("reconciliation_differences");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(x => x.ReportId).HasColumnName("report_id");
            entity.Property(x => x.PaymentReference).HasColumnName("payment_reference").HasMaxLength(100);
            entity.Property(x => x.Type).HasColumnName("type").HasMaxLength(30)
                .HasConversion(new UpperSnakeEnumConverter<DifferenceType>());
            entity.Property(x => x.Details).HasColumnName("details").HasMaxLength(500).IsRequired();
            entity.Property(x => x.Resolved).HasColumnName("resolved");
            entity.HasOne<ReconciliationReport>().WithMany(r => r.Differences).HasForeignKey(x => x.ReportId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ProcessedEvent>(entity =>
        {
            entity.ToTable("processed_events");
            entity.HasKey(x => new { x.Consumer, x.EventId });
            entity.Property(x => x.Consumer).HasColumnName("consumer").HasMaxLength(100);
            entity.Property(x => x.EventId).HasColumnName("event_id");
            entity.Property(x => x.ProcessedAt).HasColumnName("processed_at");
        });
    }
}
