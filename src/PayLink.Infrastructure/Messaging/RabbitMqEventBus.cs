using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PayLink.Contracts;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;

namespace PayLink.Infrastructure.Messaging;

public sealed class RabbitMqOptions
{
    public string Host { get; set; } = "localhost";

    public int Port { get; set; } = 5672;

    public string User { get; set; } = "guest";

    public string Password { get; set; } = "guest";

    public string Exchange { get; set; } = "paylink.events";
}

/// <summary>
/// Event bus on RabbitMQ. One topic exchange; the routing key is the event type name.
/// Every subscriber has its own durable queue ("{subscriber}.{EventType}"), so each service gets every event.
/// A message that fails is retried once, then goes to the dead-letter queue.
/// </summary>
public sealed class RabbitMqEventBus(IOptions<RabbitMqOptions> options, ILogger<RabbitMqEventBus> logger) : IEventBus, IAsyncDisposable
{
    private const string DeadLetterExchange = "paylink.events.dead";
    private const string DeadLetterQueue = "paylink.dead-letter";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly RabbitMqOptions _options = options.Value;
    private readonly SemaphoreSlim _connectionLock = new(1, 1);
    private readonly SemaphoreSlim _publishLock = new(1, 1);
    private readonly List<IChannel> _consumerChannels = [];
    private IConnection? _connection;
    private IChannel? _publishChannel;

    public async Task PublishAsync<TEvent>(TEvent @event, CancellationToken ct = default)
        where TEvent : IntegrationEvent
    {
        var channel = await GetPublishChannelAsync(ct);
        var body = JsonSerializer.SerializeToUtf8Bytes(@event, Json);
        var properties = new BasicProperties
        {
            Persistent = true,
            ContentType = "application/json",
            MessageId = @event.EventId.ToString(),
        };

        await _publishLock.WaitAsync(ct);
        try
        {
            await channel.BasicPublishAsync(_options.Exchange, typeof(TEvent).Name, false, properties, body, ct);
        }
        finally
        {
            _publishLock.Release();
        }
    }

    public async Task SubscribeAsync<TEvent>(string subscriberName, Func<TEvent, CancellationToken, Task> handler, CancellationToken ct = default)
        where TEvent : IntegrationEvent
    {
        var connection = await GetConnectionAsync(ct);
        var channel = await connection.CreateChannelAsync(cancellationToken: ct);
        await DeclareTopologyAsync(channel, ct);

        var queue = $"{subscriberName}.{typeof(TEvent).Name}";
        var arguments = new Dictionary<string, object?> { ["x-dead-letter-exchange"] = DeadLetterExchange };
        await channel.QueueDeclareAsync(queue, true, false, false, arguments, cancellationToken: ct);
        await channel.QueueBindAsync(queue, _options.Exchange, typeof(TEvent).Name, cancellationToken: ct);
        await channel.BasicQosAsync(0, 10, false, ct);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, args) =>
        {
            try
            {
                var message = JsonSerializer.Deserialize<TEvent>(args.Body.Span, Json)
                    ?? throw new InvalidOperationException("The message body is empty.");
                await handler(message, ct);
                await channel.BasicAckAsync(args.DeliveryTag, false);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Subscriber {Subscriber} failed to handle {Event} (redelivered: {Redelivered})", subscriberName, typeof(TEvent).Name, args.Redelivered);
                await channel.BasicNackAsync(args.DeliveryTag, false, !args.Redelivered);
            }
        };

        await channel.BasicConsumeAsync(queue, false, consumer, ct);
        _consumerChannels.Add(channel);
        logger.LogInformation("{Subscriber} is listening for {Event} on queue {Queue}", subscriberName, typeof(TEvent).Name, queue);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var channel in _consumerChannels)
        {
            await channel.DisposeAsync();
        }

        if (_publishChannel is not null)
        {
            await _publishChannel.DisposeAsync();
        }

        if (_connection is not null)
        {
            await _connection.DisposeAsync();
        }

        _connectionLock.Dispose();
        _publishLock.Dispose();
    }

    private async Task<IConnection> GetConnectionAsync(CancellationToken ct)
    {
        if (_connection is { IsOpen: true })
        {
            return _connection;
        }

        await _connectionLock.WaitAsync(ct);
        try
        {
            if (_connection is { IsOpen: true })
            {
                return _connection;
            }

            var factory = new ConnectionFactory
            {
                HostName = _options.Host,
                Port = _options.Port,
                UserName = _options.User,
                Password = _options.Password,
            };

            // The broker container may need a few seconds after "docker compose up".
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    _connection = await factory.CreateConnectionAsync(ct);
                    return _connection;
                }
                catch (BrokerUnreachableException) when (attempt < 15)
                {
                    logger.LogWarning("RabbitMQ is not reachable yet (attempt {Attempt}); retrying", attempt);
                    await Task.Delay(TimeSpan.FromSeconds(2), ct);
                }
            }
        }
        finally
        {
            _connectionLock.Release();
        }
    }

    private async Task<IChannel> GetPublishChannelAsync(CancellationToken ct)
    {
        if (_publishChannel is { IsOpen: true })
        {
            return _publishChannel;
        }

        var connection = await GetConnectionAsync(ct);
        await _connectionLock.WaitAsync(ct);
        try
        {
            if (_publishChannel is { IsOpen: true })
            {
                return _publishChannel;
            }

            _publishChannel = await connection.CreateChannelAsync(cancellationToken: ct);
            await DeclareTopologyAsync(_publishChannel, ct);
            return _publishChannel;
        }
        finally
        {
            _connectionLock.Release();
        }
    }

    private async Task DeclareTopologyAsync(IChannel channel, CancellationToken ct)
    {
        await channel.ExchangeDeclareAsync(_options.Exchange, ExchangeType.Topic, true, false, null, false, false, ct);
        await channel.ExchangeDeclareAsync(DeadLetterExchange, ExchangeType.Fanout, true, false, null, false, false, ct);
        await channel.QueueDeclareAsync(DeadLetterQueue, true, false, false, null, cancellationToken: ct);
        await channel.QueueBindAsync(DeadLetterQueue, DeadLetterExchange, string.Empty, cancellationToken: ct);
    }
}
