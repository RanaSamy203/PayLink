namespace PayLink.Contracts;

/// <summary>
/// Event bus used by all modules. Phase 2 starts with an in-process implementation
/// and uses RabbitMQ when the services run separately in Docker Compose.
/// </summary>
public interface IEventBus
{
    Task PublishAsync<TEvent>(TEvent @event, CancellationToken ct = default)
        where TEvent : IntegrationEvent;

    /// <summary>
    /// Registers a handler. Every distinct subscriberName gets its own copy of each event.
    /// Delivery is at least once, so handlers must ignore an EventId they have already processed.
    /// </summary>
    Task SubscribeAsync<TEvent>(string subscriberName, Func<TEvent, CancellationToken, Task> handler, CancellationToken ct = default)
        where TEvent : IntegrationEvent;
}
