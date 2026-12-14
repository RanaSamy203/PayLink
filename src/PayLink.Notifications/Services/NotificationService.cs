using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PayLink.Notifications.Domain;
using PayLink.Notifications.Persistence;
using PayLink.Notifications.Providers;

namespace PayLink.Notifications.Services;

public sealed class NotificationOptions
{
    /// <summary>One first attempt plus 3 retries (team decision 21).</summary>
    public int MaxAttempts { get; set; } = 4;

    public int RetryDelaySeconds { get; set; } = 30;

    public int RetryPollSeconds { get; set; } = 5;
}

/// <summary>
/// Creates the SMS and push messages for a payment event and delivers them (FR-22),
/// retrying a failed delivery and finally marking it undelivered (FR-23).
/// A failed delivery never affects the payment: this service only reads events.
/// </summary>
public sealed class NotificationService(
    NotificationsDbContext db,
    IEnumerable<INotificationProvider> providers,
    IOptions<NotificationOptions> options,
    TimeProvider clock,
    ILogger<NotificationService> logger)
{
    public const string Consumer = "notifications";

    /// <summary>Handles one payment event. Returns false when the same EventId was already handled.</summary>
    public async Task<bool> HandleAsync(PaymentNotice notice, CancellationToken ct = default)
    {
        if (await db.ProcessedEvents.AnyAsync(p => p.Consumer == Consumer && p.EventId == notice.EventId, ct))
        {
            logger.LogInformation("Event {EventId} was already handled; ignored", notice.EventId);
            return false;
        }

        var templates = await db.MessageTemplates
            .Where(t => t.Event == notice.Kind && t.Channel != NotificationChannel.Email)
            .ToListAsync(ct);

        var values = new Dictionary<string, string>
        {
            ["reference"] = notice.Reference,
            ["amount"] = notice.Amount.ToString("0.00", CultureInfo.InvariantCulture),
            ["biller"] = notice.BillerCode,
            ["reason"] = notice.Reason ?? string.Empty,
        };

        var now = clock.GetUtcNow().UtcDateTime;
        var created = templates.Select(template => new Notification
        {
            Id = Guid.NewGuid(),
            PaymentId = notice.PaymentId,
            TemplateCode = template.Code,
            Channel = template.Channel,
            Event = template.Event,
            Recipient = template.Channel == NotificationChannel.Push ? notice.CustomerId.ToString() : notice.CustomerPhone,
            Body = TemplateRenderer.Render(template.Text, values),
            Status = NotificationStatus.Pending,
            Attempts = 0,
            CreatedAt = now,
        }).ToList();

        db.Notifications.AddRange(created);
        db.ProcessedEvents.Add(new ProcessedEvent { Consumer = Consumer, EventId = notice.EventId, ProcessedAt = now });

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            // Two copies of the same event arrived at the same time: the unique key let only one through.
            logger.LogWarning(ex, "Event {EventId} was handled by another worker; ignored", notice.EventId);
            return false;
        }

        foreach (var notification in created)
        {
            await DeliverAsync(notification, ct);
        }

        return true;
    }

    /// <summary>One delivery attempt. On failure it schedules a retry, or marks the message undelivered after the last attempt.</summary>
    public async Task DeliverAsync(Notification notification, CancellationToken ct = default)
    {
        var maxAttempts = options.Value.MaxAttempts;
        notification.Attempts++;

        try
        {
            var provider = providers.FirstOrDefault(p => p.Channel == notification.Channel)
                ?? throw new NotificationDeliveryException($"No provider is configured for {notification.Channel}.");
            await provider.SendAsync(notification.Recipient, notification.Body, ct);
            notification.Status = NotificationStatus.Delivered;
            notification.NextRetryAt = null;
        }
        catch (NotificationDeliveryException ex)
        {
            if (notification.Attempts >= maxAttempts)
            {
                notification.Status = NotificationStatus.Undelivered;
                notification.NextRetryAt = null;
                logger.LogWarning("Notification {Id} ({Channel}) is undelivered after {Attempts} attempts: {Message}", notification.Id, notification.Channel, notification.Attempts, ex.Message);
            }
            else
            {
                notification.NextRetryAt = clock.GetUtcNow().UtcDateTime.AddSeconds(options.Value.RetryDelaySeconds);
                logger.LogInformation("Notification {Id} ({Channel}) failed on attempt {Attempts}; retry at {RetryAt}", notification.Id, notification.Channel, notification.Attempts, notification.NextRetryAt);
            }
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>Retries every pending message whose retry time has come. Returns the number of messages tried.</summary>
    public async Task<int> RetryDueAsync(CancellationToken ct = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var due = await db.Notifications
            .Where(n => n.Status == NotificationStatus.Pending && n.NextRetryAt != null && n.NextRetryAt <= now)
            .OrderBy(n => n.NextRetryAt)
            .Take(100)
            .ToListAsync(ct);

        foreach (var notification in due)
        {
            await DeliverAsync(notification, ct);
        }

        return due.Count;
    }
}
