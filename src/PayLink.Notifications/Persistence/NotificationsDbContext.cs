using Microsoft.EntityFrameworkCore;
using PayLink.Infrastructure.Persistence;
using PayLink.Notifications.Domain;

namespace PayLink.Notifications.Persistence;

public sealed class NotificationsDbContext(DbContextOptions<NotificationsDbContext> options) : DbContext(options)
{
    public DbSet<MessageTemplate> MessageTemplates => Set<MessageTemplate>();

    public DbSet<Notification> Notifications => Set<Notification>();

    public DbSet<ProcessedEvent> ProcessedEvents => Set<ProcessedEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<MessageTemplate>(entity =>
        {
            entity.ToTable("message_templates");
            entity.HasKey(x => x.Code);
            entity.Property(x => x.Code).HasColumnName("code").HasMaxLength(100);
            entity.Property(x => x.Channel).HasColumnName("channel").HasMaxLength(10)
                .HasConversion(new UpperSnakeEnumConverter<NotificationChannel>());
            entity.Property(x => x.Event).HasColumnName("event").HasMaxLength(20)
                .HasConversion(new UpperSnakeEnumConverter<NotificationEvent>());
            entity.Property(x => x.Text).HasColumnName("text").HasMaxLength(500).IsRequired();
        });

        modelBuilder.Entity<Notification>(entity =>
        {
            entity.ToTable("notifications");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
            entity.Property(x => x.PaymentId).HasColumnName("payment_id");
            entity.Property(x => x.TemplateCode).HasColumnName("template_code").HasMaxLength(100).IsRequired();
            entity.Property(x => x.Channel).HasColumnName("channel").HasMaxLength(10)
                .HasConversion(new UpperSnakeEnumConverter<NotificationChannel>());
            entity.Property(x => x.Event).HasColumnName("event").HasMaxLength(20)
                .HasConversion(new UpperSnakeEnumConverter<NotificationEvent>());
            entity.Property(x => x.Recipient).HasColumnName("recipient").HasMaxLength(200).IsRequired();
            entity.Property(x => x.Body).HasColumnName("body").HasMaxLength(1000).IsRequired();
            entity.Property(x => x.Status).HasColumnName("status").HasMaxLength(20)
                .HasConversion(new UpperSnakeEnumConverter<NotificationStatus>());
            entity.Property(x => x.Attempts).HasColumnName("attempts");
            entity.Property(x => x.NextRetryAt).HasColumnName("next_retry_at");
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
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
