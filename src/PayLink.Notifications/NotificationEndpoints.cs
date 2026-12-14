using Microsoft.EntityFrameworkCore;
using PayLink.Notifications.Domain;
using PayLink.Notifications.Persistence;
using PayLink.Notifications.Providers;

namespace PayLink.Notifications;

public sealed record NotificationDto(
    Guid Id,
    Guid? PaymentId,
    NotificationChannel Channel,
    NotificationEvent Event,
    string Recipient,
    string Body,
    NotificationStatus Status,
    int Attempts,
    DateTime? NextRetryAt,
    DateTime CreatedAt)
{
    public static NotificationDto From(Notification n) =>
        new(n.Id, n.PaymentId, n.Channel, n.Event, n.Recipient, n.Body, n.Status, n.Attempts, n.NextRetryAt, n.CreatedAt);
}

public sealed record ProviderStateRequest(bool Down);

public static class NotificationEndpoints
{
    public static IEndpointRouteBuilder MapNotificationEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/notifications").WithTags("Notifications");

        // Notifications of one payment (support, FR-20) or the latest ones.
        group.MapGet("/", async (Guid? paymentId, NotificationsDbContext db, CancellationToken ct) =>
        {
            var query = db.Notifications.AsNoTracking().AsQueryable();
            if (paymentId.HasValue)
            {
                query = query.Where(n => n.PaymentId == paymentId.Value);
            }

            var items = await query.OrderByDescending(n => n.CreatedAt).Take(200).ToListAsync(ct);
            return Results.Ok(items.Select(NotificationDto.From).ToList());
        });

        // Messages that could not be delivered after all attempts.
        group.MapGet("/undelivered", async (NotificationsDbContext db, CancellationToken ct) =>
        {
            var items = await db.Notifications.AsNoTracking()
                .Where(n => n.Status == NotificationStatus.Undelivered)
                .OrderByDescending(n => n.CreatedAt)
                .Take(200)
                .ToListAsync(ct);
            return Results.Ok(items.Select(NotificationDto.From).ToList());
        });

        // Demo and tests: switch a mock provider down or up (hard case 5: the SMS provider is down).
        group.MapPut("/mock-providers/{channel}", (string channel, ProviderStateRequest request, ProviderSwitch providerSwitch) =>
        {
            if (!Enum.TryParse<NotificationChannel>(channel, true, out var parsed))
            {
                return Results.BadRequest(new { error = "The channel must be Sms, Email or Push." });
            }

            providerSwitch.SetDown(parsed, request.Down);
            return Results.Ok(new { channel = parsed, down = request.Down });
        });

        return app;
    }
}
