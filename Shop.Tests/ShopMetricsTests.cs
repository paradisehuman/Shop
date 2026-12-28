using System.Diagnostics.Metrics;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shop.Domain.Entities;
using Shop.Domain.Events.Customer;
using Shop.Infrastructure.DataAccess;
using Shop.Infrastructure.Monitoring;
using Shop.Infrastructure.Outbox;

namespace Shop.Tests;

public class ShopMetricsTests
{
    [Fact]
    public async Task WaitingEvents_Should_NotIncludeUnreadableOnes()
    {
        var database = Guid.NewGuid().ToString();
        await using var services = new ServiceCollection().AddMetrics()
            .AddDbContext<ShopDbContext>(options => options.UseInMemoryDatabase(database))
            .AddSingleton<ShopMetrics>().BuildServiceProvider();
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopDbContext>();
        var messages = Enumerable.Range(0, 3).Select(_ => new OutboxMessage(new CustomerCreatedEvent(new Customer("Test")))).ToList();
        messages[0].MarkUnreadable("Unknown type");
        db.AddRange(messages);
        await db.SaveChangesAsync();

        services.GetRequiredService<ShopMetrics>();

        Measure(services.GetRequiredService<IMeterFactory>()).Should().Be(2);
    }

    private static int? Measure(IMeterFactory meters)
    {
        int? measured = null;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Name == "shop.events.waiting" && instrument.Meter.Scope == meters) l.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<int>((_, value, _, _) => measured = value);
        listener.Start();
        listener.RecordObservableInstruments();
        return measured;
    }
}
