using Microsoft.Extensions.Logging.Abstractions;
using PayLink.Contracts;
using PayLink.Infrastructure.Messaging;

namespace PayLink.Tests.Messaging;

public class InMemoryEventBusTests
{
    private static PaymentCompletedEvent NewEvent() => new(
        Guid.NewGuid(), DateTime.UtcNow, Guid.NewGuid(), "PL-1", Guid.NewGuid(), "01012345678", "ELECTROCO", 350.00m, 2.50m);

    [Fact]
    public async Task Publish_DeliversTheEventToEverySubscriber()
    {
        var bus = new InMemoryEventBus(NullLogger<InMemoryEventBus>.Instance);
        var received = new List<string>();
        await bus.SubscribeAsync<PaymentCompletedEvent>("notifications", (_, _) =>
        {
            received.Add("notifications");
            return Task.CompletedTask;
        });
        await bus.SubscribeAsync<PaymentCompletedEvent>("reconciliation", (_, _) =>
        {
            received.Add("reconciliation");
            return Task.CompletedTask;
        });

        await bus.PublishAsync(NewEvent());

        Assert.Equal(new[] { "notifications", "reconciliation" }, received);
    }

    [Fact]
    public async Task Publish_WithoutSubscribers_DoesNothing()
    {
        var bus = new InMemoryEventBus(NullLogger<InMemoryEventBus>.Instance);

        await bus.PublishAsync(NewEvent());
    }

    [Fact]
    public async Task Publish_OnlyReachesSubscribersOfThatEventType()
    {
        var bus = new InMemoryEventBus(NullLogger<InMemoryEventBus>.Instance);
        var failedEvents = 0;
        await bus.SubscribeAsync<PaymentFailedEvent>("notifications", (_, _) =>
        {
            failedEvents++;
            return Task.CompletedTask;
        });

        await bus.PublishAsync(NewEvent());

        Assert.Equal(0, failedEvents);
    }

    [Fact]
    public async Task Publish_AFailingSubscriberDoesNotStopTheOthers()
    {
        var bus = new InMemoryEventBus(NullLogger<InMemoryEventBus>.Instance);
        var secondCalled = false;
        await bus.SubscribeAsync<PaymentCompletedEvent>("broken", (_, _) => throw new InvalidOperationException("boom"));
        await bus.SubscribeAsync<PaymentCompletedEvent>("healthy", (_, _) =>
        {
            secondCalled = true;
            return Task.CompletedTask;
        });

        await bus.PublishAsync(NewEvent());

        Assert.True(secondCalled);
    }
}
