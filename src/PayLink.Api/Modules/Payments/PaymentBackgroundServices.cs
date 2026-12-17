using Microsoft.Extensions.Options;
using PayLink.Contracts;

namespace PayLink.Api.Modules.Payments;

public sealed class PaymentRetryService(
    IServiceScopeFactory scopes,
    IOptions<PaymentOptions> options,
    ILogger<PaymentRetryService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var paymentService = scope.ServiceProvider.GetRequiredService<PaymentService>();
                await paymentService.RetryDueAsync(stoppingToken);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Payment retry polling failed.");
            }
            await Task.Delay(TimeSpan.FromSeconds(options.Value.RetryPollSeconds), stoppingToken);
        }
    }
}

public sealed class PaymentReconciliationSubscriber(
    IEventBus bus,
    IServiceScopeFactory scopes) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await bus.SubscribeAsync<PaymentReconciledEvent>("payments-api-reconciliation",
            async (evt, ct) =>
            {
                await using var scope = scopes.CreateAsyncScope();
                var service = scope.ServiceProvider.GetRequiredService<PaymentService>();
                await service.ApplyReconciliationAsync(evt, ct);
            }, stoppingToken);
        await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken);
    }
}
