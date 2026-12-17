using Microsoft.Extensions.Options;
using PayLink.Contracts;
using PayLink.Notifications.Domain;

namespace PayLink.Notifications.Services;

/// <summary>Observer: listens to the payment events on the event bus and hands each one to NotificationService.</summary>
public sealed class PaymentEventSubscriber(IEventBus bus, IServiceScopeFactory scopes) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await bus.SubscribeAsync<PaymentCompletedEvent>(NotificationService.Consumer, (e, ct) => HandleAsync(
            new PaymentNotice(e.EventId, NotificationEvent.Completed, e.PaymentId, e.CustomerId, e.CustomerPhone, e.Reference, e.BillerCode, e.Amount, null), ct), stoppingToken);

        await bus.SubscribeAsync<PaymentFailedEvent>(NotificationService.Consumer, (e, ct) => HandleAsync(
            new PaymentNotice(e.EventId, NotificationEvent.Failed, e.PaymentId, e.CustomerId, e.CustomerPhone, e.Reference, e.BillerCode, e.Amount, e.Reason), ct), stoppingToken);

        await bus.SubscribeAsync<PaymentUnknownEvent>(NotificationService.Consumer, (e, ct) => HandleAsync(
            new PaymentNotice(e.EventId, NotificationEvent.Processing, e.PaymentId, e.CustomerId, e.CustomerPhone, e.Reference, e.BillerCode, e.Amount, null), ct), stoppingToken);
    }

    private async Task HandleAsync(PaymentNotice notice, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<NotificationService>();
        await service.HandleAsync(notice, ct);
    }
}

/// <summary>Background loop: every few seconds it retries the messages whose retry time has come.</summary>
public sealed class NotificationRetryService(IServiceScopeFactory scopes, IOptions<NotificationOptions> options, ILogger<NotificationRetryService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(options.Value.RetryPollSeconds), stoppingToken);
                using var scope = scopes.CreateScope();
                var service = scope.ServiceProvider.GetRequiredService<NotificationService>();
                await service.RetryDueAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "The notification retry loop failed; it will try again");
            }
        }
    }
}
