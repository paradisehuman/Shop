namespace FakePayments;

/// <summary>Tells the shop about each payment, also if the customer never goes back there.</summary>
public class ShopNotifier(PaymentStore store, IHttpClientFactory clients, IConfiguration configuration, ILogger<ShopNotifier> logger)
    : BackgroundService
{
    public const string Client = "shop";
    private static readonly TimeSpan GiveUpAfter = TimeSpan.FromMinutes(5);
    private readonly TimeSpan _interval = configuration.GetValue("MessageInterval", TimeSpan.FromSeconds(5));
    private readonly SemaphoreSlim _paid = new(0);

    /// <summary>Sends the message now instead of at the next interval.</summary>
    public void Wake() => _paid.Release();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (true)
            {
                await Task.WhenAll(store.FindUntold(DateTimeOffset.UtcNow - GiveUpAfter).Select(p => TellAsync(p, stoppingToken)));
                await _paid.WaitAsync(_interval, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The app is shutting down.
        }
    }

    private async Task TellAsync(Payment payment, CancellationToken stoppingToken)
    {
        try
        {
            using var response = await clients.CreateClient(Client).PostAsync(payment.NotifyUrl, null, stoppingToken);
            if (response.IsSuccessStatusCode) store.Change(payment.Id, p => p with { IsShopTold = true });
            else logger.LogWarning("The shop answered {Status} to the message about payment {Id}", (int)response.StatusCode, payment.Id);
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogWarning("The shop did not answer the message about payment {Id}: {Reason}", payment.Id, exception.Message);
        }
    }
}
