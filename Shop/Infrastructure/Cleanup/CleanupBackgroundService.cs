using Microsoft.Extensions.Options;
using Shop.Infrastructure.Options;

namespace Shop.Infrastructure.Cleanup;

/// <summary>Regularly deletes old baskets, unpaid payments and old inbox rows.</summary>
public class CleanupBackgroundService(
    IServiceScopeFactory scopeFactory,
    IOptions<CleanupOptions> options,
    ILogger<CleanupBackgroundService> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.Interval);

        try
        {
            // Not right at the start: events that waited while the app was down can be repeats, and the inbox has to
            // recognise them first.
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await DeleteAsync("baskets", cleaner =>
                    cleaner.DeleteBasketsAsync(DateTimeOffset.UtcNow - options.Value.KeepBaskets, stoppingToken), stoppingToken);
                await DeleteAsync("unpaid payments", cleaner =>
                    cleaner.DeleteUnpaidPaymentsAsync(DateTimeOffset.UtcNow - options.Value.KeepUnpaidPayments, stoppingToken), stoppingToken);
                await DeleteAsync("inbox rows", cleaner =>
                    cleaner.DeleteInboxMessagesAsync(DateTime.UtcNow - options.Value.KeepInbox, stoppingToken), stoppingToken);
            }
        }
        catch (Exception) when (stoppingToken.IsCancellationRequested)
        {
            // The app is shutting down. SQL Server sometimes answers a cancelled query with an ordinary error.
        }
    }

    // Each kind has its own scope, so one that fails does not stop the others.
    private async Task DeleteAsync(string what, Func<OldDataCleaner, Task<int>> delete, CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var deleted = await delete(scope.ServiceProvider.GetRequiredService<OldDataCleaner>());
            if (deleted > 0) logger.LogInformation("Deleted {Count} old {What}", deleted, what);
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Deleting old {What} failed and will be retried", what);
        }
    }
}
