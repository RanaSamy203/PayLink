namespace PayLink.Notifications.Domain;

public enum NotificationChannel
{
    Sms,
    Email,
    Push,
}

public enum NotificationEvent
{
    Completed,
    Failed,
    Processing,
}

public enum NotificationStatus
{
    Pending,
    Delivered,
    Undelivered,
}

public sealed class MessageTemplate
{
    public string Code { get; set; } = string.Empty;

    public NotificationChannel Channel { get; set; }

    public NotificationEvent Event { get; set; }

    public string Text { get; set; } = string.Empty;
}

public sealed class Notification
{
    public Guid Id { get; set; }

    /// <summary>Id of the payment. There is no database foreign key: payments belong to another module.</summary>
    public Guid? PaymentId { get; set; }

    public string TemplateCode { get; set; } = string.Empty;

    public NotificationChannel Channel { get; set; }

    public NotificationEvent Event { get; set; }

    public string Recipient { get; set; } = string.Empty;

    public string Body { get; set; } = string.Empty;

    public NotificationStatus Status { get; set; }

    public int Attempts { get; set; }

    public DateTime? NextRetryAt { get; set; }

    public DateTime CreatedAt { get; set; }
}

/// <summary>Remembers which events a consumer already handled, so a repeated event does nothing (at-least-once delivery).</summary>
public sealed class ProcessedEvent
{
    public string Consumer { get; set; } = string.Empty;

    public Guid EventId { get; set; }

    public DateTime ProcessedAt { get; set; }
}

/// <summary>What Notifications needs to know about a payment event.</summary>
public sealed record PaymentNotice(
    Guid EventId,
    NotificationEvent Kind,
    Guid PaymentId,
    Guid CustomerId,
    string CustomerPhone,
    string Reference,
    string BillerCode,
    decimal Amount,
    string? Reason);
