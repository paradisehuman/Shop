using System.Diagnostics.Metrics;
using Shop.Infrastructure.DataAccess;

namespace Shop.Infrastructure.Monitoring;

public class ShopMetrics
{
    private readonly IServiceScopeFactory _scopeFactory;

    public ShopMetrics(IMeterFactory meters, IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
        meters.Create(ShopMonitoring.SourceName).CreateObservableGauge("shop.events.waiting", CountWaitingEvents,
            description: "Events in the outbox that are not sent yet.");
    }

    /// <summary>Runs only when the metrics are collected, not for every event.</summary>
    private int CountWaitingEvents()
    {
        using var scope = _scopeFactory.CreateScope();
        return scope.ServiceProvider.GetRequiredService<ShopDbContext>().OutboxMessages.Count(m => m.Error == null);
    }
}
