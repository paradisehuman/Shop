using Rebus.Bus;
using Rebus.Config;
using Rebus.Serialization.Json;
using Rebus.ServiceProvider;
using Shop.Domain.Events.Basket;
using Shop.Domain.Events.Customer;
using Shop.Domain.Events.Discount;
using Shop.Domain.Events.Order;
using Shop.Domain.Events.Payment;
using Shop.Domain.Events.Product;
using Shop.Domain.Events.Stock;
using Shop.Infrastructure.Options;
using Shop.Infrastructure.Outbox;

namespace Shop.Infrastructure;

/// <summary>
/// The connection to RabbitMQ. It is made in the background, for as long as it takes, so the shop can open without it.
/// Rebus's own AddRebus would hold up the start of the app, and stop it after a minute.
/// </summary>
public class EventBus(
    IServiceProvider services,
    RabbitMqOptions rabbitMq,
    ILoggerFactory loggerFactory,
    ILogger<EventBus> logger)
    : BackgroundService
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

    private readonly TaskCompletionSource<IBus> _connected = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Waits until there is a connection. It is cancelled when the app stops.</summary>
    public Task<IBus> Connected => _connected.Task;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            _connected.TrySetResult(await ConnectWithRetriesAsync(stoppingToken));
        }
        catch (Exception) when (stoppingToken.IsCancellationRequested)
        {
            // The app is shutting down. This ends the wait of whoever wants to send an event.
            _connected.TrySetCanceled(stoppingToken);
        }
    }

    private async Task<IBus> ConnectWithRetriesAsync(CancellationToken stoppingToken)
    {
        while (true)
        {
            // Rebus blocks its thread while it tries to connect, for up to a minute. The app must be able to stop meanwhile.
            var connecting = Task.Run(ConnectAsync, stoppingToken);
            try
            {
                return await connecting.WaitAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // Nobody waits for this connection any more. Left open, it would go on taking events.
                _ = connecting.ContinueWith(c => c.Result.Dispose(), TaskContinuationOptions.OnlyOnRanToCompletion);
                throw;
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Connecting to RabbitMQ failed and will be retried. Until then, events wait");
                await Task.Delay(RetryDelay, stoppingToken);
            }
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);

        // Lets the consumers finish what they are doing.
        if (Connected.IsCompletedSuccessfully) (await Connected).Dispose();
    }

    private async Task<IBus> ConnectAsync()
    {
        var rebus = Configure.With(new DependencyInjectionHandlerActivator(services))
            .Logging(l => l.MicrosoftExtensionsLogging(loggerFactory))
            .Transport(t => t.UseRabbitMq(rabbitMq.ConnectionString, "shop-events"))
            .Serialization(s => s.UseSystemTextJson(EventJson.Options))
            .Options(o => o.EnableDiagnosticSources()) // for ShopMonitoring
            .Create();

        try
        {
            await SubscribeAsync(rebus.Bus);
            return rebus.Start();
        }
        catch
        {
            rebus.Bus.Dispose();
            throw;
        }
    }

    private static async Task SubscribeAsync(IBus bus)
    {
        await bus.Subscribe<CustomerCreatedEvent>();
        await bus.Subscribe<ProductCreatedEvent>();
        await bus.Subscribe<ProductAvailableEvent>();
        await bus.Subscribe<ProductStockUpdatedEvent>();
        await bus.Subscribe<BasketCreatedEvent>();
        await bus.Subscribe<BasketItemAddedEvent>();
        await bus.Subscribe<BasketItemRemovedEvent>();
        await bus.Subscribe<BasketItemsReleasedEvent>();
        await bus.Subscribe<DiscountAppliedEvent>();
        await bus.Subscribe<DiscountCreatedEvent>();
        await bus.Subscribe<BasketCompletedEvent>();
        await bus.Subscribe<OrderCreatedEvent>();
        await bus.Subscribe<OrderShippedEvent>();
        await bus.Subscribe<OrderCancelledEvent>();
        await bus.Subscribe<ReturnRegisteredEvent>();
        await bus.Subscribe<ReturnArrivedEvent>();
        await bus.Subscribe<PaymentRefusedEvent>();
    }
}
