using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Shop.Application.Contracts;
using Shop.Domain.Contracts;
using Shop.Infrastructure.Options;

namespace Shop.Infrastructure.Baskets;

/// <summary>Puts the stock of abandoned baskets back on sale.</summary>
public class BasketReleaseBackgroundService(
    IServiceScopeFactory scopeFactory,
    IOptions<BasketReservationOptions> options,
    ILogger<BasketReleaseBackgroundService> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.CheckInterval);

        try
        {
            do
            {
                await ReleaseInactiveBasketsAsync(stoppingToken);
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (Exception) when (stoppingToken.IsCancellationRequested)
        {
            // The app is shutting down. SQL Server sometimes answers a cancelled query with an ordinary error.
        }
    }

    private async Task ReleaseInactiveBasketsAsync(CancellationToken stoppingToken)
    {
        var inactiveSince = DateTimeOffset.UtcNow - options.Value.Duration;
        List<Guid> baskets;
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            baskets = await scope.ServiceProvider.GetRequiredService<IBasketRepository>().GetInactiveIdsAsync(inactiveSince);
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Looking for inactive baskets failed and will be retried");
            return;
        }

        foreach (var basket in baskets)
        {
            stoppingToken.ThrowIfCancellationRequested();
            await ReleaseAsync(basket, inactiveSince);
        }
    }

    // Each basket has its own DbContext and save, so one that fails does not stop the others.
    private async Task ReleaseAsync(Guid basket, DateTimeOffset inactiveSince)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IBasketService>()
                .ReleaseInactiveBasketAsync(basket, inactiveSince);
        }
        catch (DbUpdateConcurrencyException)
        {
            logger.LogInformation("Basket {Basket} or its stock changed while it was being released. It will be checked again", basket);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Releasing basket {Basket} failed and will be retried", basket);
        }
    }
}
