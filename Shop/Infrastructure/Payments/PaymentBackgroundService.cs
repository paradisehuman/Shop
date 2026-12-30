using Microsoft.Extensions.Options;
using Shop.Application.Contracts;
using Shop.Domain.Contracts;
using Shop.Domain.Exceptions;
using Shop.Infrastructure.Options;

namespace Shop.Infrastructure.Payments;

/// <summary>
/// Ends payments whose time is over, and sends money back that belongs to no order, to a cancelled one, or to items that were
/// returned.
/// </summary>
public class PaymentBackgroundService(
    IServiceScopeFactory scopeFactory,
    IOptions<PaymentOptions> options,
    ILogger<PaymentBackgroundService> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (true)
            {
                var succeeded =
                    await ForEachAsync("Ending payment", (payments, now) => payments.GetOverdueIdsAsync(now),
                        (service, id) => service.SettleOverdueAsync(id), stoppingToken) &&
                    await ForEachAsync("Returning the money of payment", (payments, now) => payments.GetIdsToReturnAsync(now),
                        (service, id) => service.ReturnMoneyAsync(id), stoppingToken) &&
                    await ForEachAsync("Refunding return", (payments, now) => payments.GetReturnIdsToRefundAsync(now),
                        (service, id) => service.RefundReturnAsync(id), stoppingToken);
                await Task.Delay(succeeded ? options.Value.CheckInterval : options.Value.RetryInterval, stoppingToken);
            }
        }
        catch (Exception) when (stoppingToken.IsCancellationRequested)
        {
            // The app is shutting down. SQL Server sometimes answers a cancelled query with an ordinary error.
        }
    }

    /// <summary>False if the database or the provider doesn't answer. Then the other payments would only wait for it too.</summary>
    private async Task<bool> ForEachAsync(string what, Func<IPaymentRepository, DateTimeOffset, Task<List<Guid>>> find,
        Func<IPaymentService, Guid, Task> handle, CancellationToken stoppingToken)
    {
        List<Guid> ids;
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            ids = await find(scope.ServiceProvider.GetRequiredService<IPaymentRepository>(), DateTimeOffset.UtcNow);
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Looking for payments failed and will be retried");
            return false;
        }

        foreach (var id in ids)
        {
            stoppingToken.ThrowIfCancellationRequested();
            try
            {
                // Each payment has its own DbContext and save, so one that fails does not stop the others.
                await using var scope = scopeFactory.CreateAsyncScope();
                await handle(scope.ServiceProvider.GetRequiredService<IPaymentService>(), id);
            }
            catch (PaymentUnavailableException)
            {
                // The reason is already in the log. If the provider still answers, only this payment has a problem.
                if (!await IsProviderAnsweringAsync(stoppingToken)) return false;
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "{What} {Id} failed and will be retried", what, id);
            }
        }

        return true;
    }

    private async Task<bool> IsProviderAnsweringAsync(CancellationToken stoppingToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IPaymentProvider>().AnswersAsync(stoppingToken);
    }
}
