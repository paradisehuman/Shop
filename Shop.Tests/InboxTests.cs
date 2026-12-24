using AwesomeAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Shop.Domain.Contracts;
using Shop.Domain.Entities;
using Shop.Domain.Events;
using Shop.Domain.Events.Customer;
using Shop.Infrastructure.DataAccess;
using Shop.Infrastructure.Inbox;

namespace Shop.Tests;

/// <summary>Uses SQLite, because EF Core's in-memory provider has no transactions.</summary>
public sealed class InboxTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    public InboxTests()
    {
        _connection.Open();
        using var db = CreateDb();
        db.Database.EnsureCreated();
    }

    [Fact]
    public async Task RepeatedEvent_Should_BeHandledOnce()
    {
        var message = new CustomerCreatedEvent(new Customer("Test"));
        var handled = 0;

        await DeliverAsync(message, _ => { handled++; return Task.CompletedTask; });
        await DeliverAsync(message, _ => { handled++; return Task.CompletedTask; });

        handled.Should().Be(1);
    }

    [Fact]
    public async Task DifferentEvents_Should_EachBeHandled()
    {
        var handled = 0;

        await DeliverAsync(new CustomerCreatedEvent(new Customer("A")), _ => { handled++; return Task.CompletedTask; });
        await DeliverAsync(new CustomerCreatedEvent(new Customer("B")), _ => { handled++; return Task.CompletedTask; });

        handled.Should().Be(2);
    }

    [Fact]
    public async Task FailedHandler_Should_UndoItsChangesAndRunAgain()
    {
        var message = new CustomerCreatedEvent(new Customer("Test"));

        var fail = () => DeliverAsync(message, async db =>
        {
            db.Customers.Add(new Customer("Written by the handler"));
            await db.SaveChangesAsync();
            throw new IOException("Simulated failure");
        });
        await fail.Should().ThrowAsync<IOException>();
        (await CreateDb().Customers.CountAsync()).Should().Be(0);

        await DeliverAsync(message, db =>
        {
            db.Customers.Add(new Customer("Written by the handler"));
            return Task.CompletedTask;
        });
        (await CreateDb().Customers.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task SameEvent_Should_BeHandledByEachConsumer()
    {
        var handled = new List<string>();
        var eventId = Guid.NewGuid();

        foreach (var consumer in new[] { "First", "Second", "First" })
        {
            await using var db = CreateDb();
            await CreateInbox(db).HandleOnceAsync(eventId, consumer, () =>
            {
                handled.Add(consumer);
                return Task.CompletedTask;
            });
        }

        handled.Should().Equal("First", "Second");
    }

    public void Dispose() => _connection.Dispose();

    private async Task DeliverAsync(CustomerCreatedEvent message, Func<ShopDbContext, Task> handler)
    {
        await using var db = CreateDb();
        await new TestConsumer(CreateInbox(db), () => handler(db)).Handle(message);
    }

    private static IInbox CreateInbox(ShopDbContext db) => new EventInbox(db, NullLogger<EventInbox>.Instance);

    private ShopDbContext CreateDb() =>
        new(new DbContextOptionsBuilder<ShopDbContext>().UseSqlite(_connection).Options);

    private class TestConsumer(IInbox inbox, Func<Task> handler) : IdempotentConsumer<CustomerCreatedEvent>(inbox)
    {
        protected override Task HandleOnce(CustomerCreatedEvent message) => handler();
    }
}
