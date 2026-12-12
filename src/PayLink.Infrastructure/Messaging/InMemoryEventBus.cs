using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using PayLink.Contracts;

namespace PayLink.Infrastructure.Messaging;

/// <summary>Event bus that delivers events inside one process. Used first, and in unit tests.</summary>
public sealed class InMemoryEventBus(ILogger<InMemoryEventBus> logger) : IEventBus
{
    private readonly ConcurrentDictionary<Type, List<Handler>> _handlers = new();

    public async Task PublishAsync<TEvent>(TEvent @event, CancellationToken ct = default)
        where TEvent : IntegrationEvent
    {
        if (!_handlers.TryGetValue(typeof(TEvent), out var list))
        {
            return;
        }

        Handler[] snapshot;
        lock (list)
        {
            snapshot = list.ToArray();
        }

        foreach (var handler in snapshot)
        {
            try
            {
                await handler.Invoke(@event, ct);
            }
            catch (Exception ex)
            {
                // One failing subscriber must not stop the others, as with a real broker.
                logger.LogError(ex, "Subscriber {Subscriber} failed to handle {Event}", handler.Name, typeof(TEvent).Name);
            }
        }
    }

    public Task SubscribeAsync<TEvent>(string subscriberName, Func<TEvent, CancellationToken, Task> handler, CancellationToken ct = default)
        where TEvent : IntegrationEvent
    {
        var list = _handlers.GetOrAdd(typeof(TEvent), _ => new List<Handler>());
        lock (list)
        {
            list.Add(new Handler(subscriberName, (e, token) => handler((TEvent)e, token)));
        }

        return Task.CompletedTask;
    }

    private sealed record Handler(string Name, Func<object, CancellationToken, Task> Invoke);
}
