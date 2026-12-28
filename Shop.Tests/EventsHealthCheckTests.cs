using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Shop.Domain.Entities;
using Shop.Domain.Events.Customer;
using Shop.Infrastructure.DataAccess;
using Shop.Infrastructure.Health;
using Shop.Infrastructure.Outbox;

namespace Shop.Tests;

public class EventsHealthCheckTests
{
    private readonly ShopDbContext _db = new(new DbContextOptionsBuilder<ShopDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .Options);

    [Theory]
    [InlineData(null, HealthStatus.Healthy)]
    [InlineData(10, HealthStatus.Healthy)]
    [InlineData(70, HealthStatus.Degraded)]
    public async Task Events_Should_BeDegraded_When_OneWaitsForLong(int? seconds, HealthStatus expected)
    {
        if (seconds is not null) await AddEventAsync(seconds.Value);

        (await CheckAsync()).Should().Be(expected);
    }

    [Fact]
    public async Task UnreadableEvents_Should_NotCount()
    {
        // They stay in the outbox for good, and are not waiting for RabbitMQ.
        (await AddEventAsync(70)).MarkUnreadable("Unknown type");
        await _db.SaveChangesAsync();

        (await CheckAsync()).Should().Be(HealthStatus.Healthy);
    }

    private async Task<OutboxMessage> AddEventAsync(int secondsAgo)
    {
        var message = new OutboxMessage(new CustomerCreatedEvent(new Customer("Test")));
        _db.Add(message).Property(m => m.OccurredOn).CurrentValue = DateTime.UtcNow.AddSeconds(-secondsAgo);
        await _db.SaveChangesAsync();
        return message;
    }

    private async Task<HealthStatus> CheckAsync() =>
        (await new EventsHealthCheck(_db).CheckHealthAsync(new HealthCheckContext())).Status;
}
