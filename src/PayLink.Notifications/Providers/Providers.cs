using System.Collections.Concurrent;
using PayLink.Notifications.Domain;

namespace PayLink.Notifications.Providers;

public sealed class NotificationDeliveryException(string message) : Exception(message)
{
}

/// <summary>A channel provider (SMS, e-mail, push). SendAsync throws NotificationDeliveryException when delivery fails.</summary>
public interface INotificationProvider
{
    NotificationChannel Channel { get; }

    Task SendAsync(string recipient, string body, CancellationToken ct);
}

/// <summary>Lets a demo or a test switch a mock provider "down" and "up" while the service runs (hard case 5).</summary>
public sealed class ProviderSwitch
{
    private readonly ConcurrentDictionary<NotificationChannel, bool> _down = new();

    public bool IsDown(NotificationChannel channel) => _down.TryGetValue(channel, out var down) && down;

    public void SetDown(NotificationChannel channel, bool down) => _down[channel] = down;
}

/// <summary>Mock provider: writes the message to the log instead of sending it.</summary>
public sealed class MockNotificationProvider(NotificationChannel channel, ProviderSwitch providerSwitch, ILogger<MockNotificationProvider> logger) : INotificationProvider
{
    public NotificationChannel Channel => channel;

    public Task SendAsync(string recipient, string body, CancellationToken ct)
    {
        if (providerSwitch.IsDown(channel))
        {
            throw new NotificationDeliveryException($"The {channel} provider is down.");
        }

        logger.LogInformation("[{Channel}] to {Recipient}: {Body}", channel, recipient, body);
        return Task.CompletedTask;
    }
}
