namespace Shop.Infrastructure.Email;

/// <summary>Sends waiting emails every few seconds.</summary>
public class EmailBackgroundService(IServiceScopeFactory scopeFactory, ILogger<EmailBackgroundService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

    /// <summary>Longer, so that an email server that is down for hours does not fill the log.</summary>
    private static readonly TimeSpan IntervalAfterFailure = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (true)
            {
                var succeeded = await SendWaitingAsync(stoppingToken);
                await Task.Delay(succeeded ? Interval : IntervalAfterFailure, stoppingToken);
            }
        }
        catch (Exception) when (stoppingToken.IsCancellationRequested)
        {
            // The app is shutting down. SQL Server sometimes answers a cancelled query with an ordinary error.
        }
    }

    private async Task<bool> SendWaitingAsync(CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<EmailSender>().SendWaitingAsync(stoppingToken);
            return true;
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Sending emails failed and will be retried");
            return false;
        }
    }
}
