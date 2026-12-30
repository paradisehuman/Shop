using System.Text.Json;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Shop.Domain.Entities;
using Shop.Domain.Events;
using Shop.Domain.Events.Basket;
using Shop.Domain.Events.Customer;
using Shop.Domain.Events.Discount;
using Shop.Domain.Events.Stock;
using Shop.Domain.ValueObjects;
using Shop.Infrastructure.Contracts;
using Shop.Infrastructure.DataAccess;
using Shop.Infrastructure.Outbox;

namespace Shop.Tests;

public class OutboxTests
{
    private readonly string _database = Guid.NewGuid().ToString();
    private readonly FakeDispatcher _dispatcher = new();

    [Fact]
    public async Task Save_Should_StoreEventsWithTheChange()
    {
        await using var db = CreateDb();
        var customer = new Customer("Test");

        await SaveAsync(db, customer);

        customer.DomainEvents.Should().BeEmpty();
        var stored = (await db.OutboxMessages.SingleAsync()).ReadEvent();
        stored.Should().BeOfType<CustomerCreatedEvent>().Which.Customer.Id.Should().Be(customer.Id);
    }

    [Fact]
    public async Task FailedSave_Should_StoreNothing()
    {
        await using (var db = CreateDb(new FailingSave()))
        {
            var act = () => SaveAsync(db, new Customer("Test"));
            await act.Should().ThrowAsync<DbUpdateException>();
        }

        await using var check = CreateDb();
        (await check.OutboxMessages.AnyAsync()).Should().BeFalse();
        (await check.Customers.AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task OneSave_Should_StoreEventsOfEveryChangedEntity()
    {
        await using var db = CreateDb();
        var product = new Product("picture", "Product", "Description", new Price(10m), new Stock(5));
        var basket = new Basket(Guid.NewGuid());
        db.AddRange(product, basket);
        await db.SaveChangesAsync();
        db.OutboxMessages.RemoveRange(db.OutboxMessages);

        basket.AddItem(product, 2);
        product.Stock.ReduceStock(2);
        await db.SaveChangesAsync();

        var stored = await db.OutboxMessages.OrderBy(m => m.Id).ToListAsync();
        // In any order: events of different entities can have exactly the same time.
        stored.Select(m => m.ReadEvent().GetType()).Should()
            .BeEquivalentTo([typeof(BasketItemAddedEvent), typeof(ProductStockUpdatedEvent)]);
    }

    [Fact]
    public async Task Processor_Should_KeepEventsUntilTheyAreSent()
    {
        await using (var db = CreateDb())
        {
            await SaveAsync(db, new Customer("First"));
            await SaveAsync(db, new Customer("Second"));
        }

        _dispatcher.IsDown = true;
        var send = () => SendPendingAsync();
        await send.Should().ThrowAsync<IOException>();
        (await CountPendingAsync()).Should().Be(2);

        _dispatcher.IsDown = false;
        await SendPendingAsync();
        (await CountPendingAsync()).Should().Be(0);
        _dispatcher.Sent.Cast<CustomerCreatedEvent>().Select(e => e.Customer.FirstName).Should().Equal("First", "Second");
    }

    [Fact]
    public async Task UnreadableEvent_Should_NotBlockLaterEvents()
    {
        await using (var db = CreateDb())
        {
            var broken = new OutboxMessage(new CustomerCreatedEvent(new Customer("Broken")));
            db.OutboxMessages.Add(broken).Property(m => m.Type).CurrentValue = "Shop.RemovedEvent";
            await db.SaveChangesAsync();
            await SaveAsync(db, new Customer("Fine"));
        }

        await SendPendingAsync();

        _dispatcher.Sent.Should().ContainSingle();
        await using var check = CreateDb();
        (await check.OutboxMessages.SingleAsync()).Error.Should().NotBeNull();
    }

    [Fact]
    public void Events_Should_KeepAllData_When_StoredAndReadBack()
    {
        var product = new Product(Guid.NewGuid(), "picture", "Product", "Description", new Price(10m), new Stock(5));
        var basket = new Basket(Guid.NewGuid());
        basket.AddItem(product, 2).Reserve();
        basket.ReleaseItems();
        basket.ReserveItems();
        product.Update("picture", "Product", "Description", new Price(20m)); // the basket keeps the old price
        product.PutOnSale(false);
        var discount = new Discount(0.05m, "5% off", basket.CustomerId);
        basket.StartPaying(discount);
        discount.MarkAsUsed();
        basket.CompletePurchase();

        var order = new Order(basket.CustomerId, basket.Items, basket.TotalPrice, TestAddress.Home);
        order.Ship();
        var parcel = order.RegisterReturn([(product.Id, 2)], DateTimeOffset.UtcNow);
        order.ReceiveReturn(parcel.Id, new Dictionary<Guid, int>(), DateTimeOffset.UtcNow);
        order.DomainEvents.Should().HaveCount(4);
        var soldOut = new Product(Guid.NewGuid(), "picture", "Product", "Description", new Price(10m), new Stock(0));
        soldOut.ReturnStock(1);
        var payment = new Payment(basket.CustomerId, basket.Id, new Price(19m), TestAddress.Home, DateTimeOffset.UtcNow);
        payment.Refuse();

        foreach (var domainEvent in basket.DomainEvents.Append(new DiscountCreatedEvent(discount)).Concat(order.DomainEvents)
                     .Concat(soldOut.DomainEvents).Concat(payment.DomainEvents))
        {
            var stored = new OutboxMessage(domainEvent);
            var readBack = new OutboxMessage(stored.ReadEvent());

            readBack.Payload.Should().Be(stored.Payload);
            readBack.OccurredOn.Should().Be(domainEvent.OccurredOn);
        }
    }

    [Fact]
    public void ProductEventStoredBeforeIsOnSaleExisted_Should_BeOnSale()
    {
        var product = JsonSerializer.Deserialize<Product>(
            """{"Id":"11111111-1111-1111-1111-111111111111","Picture":"p","Title":"t","Description":"d","Price":{"Value":1},"Stock":{"Quantity":1}}""",
            EventJson.Options)!;

        product.IsOnSale.Should().BeTrue();
    }

    private ShopDbContext CreateDb(params IInterceptor[] interceptors) =>
        new(new DbContextOptionsBuilder<ShopDbContext>()
            .UseInMemoryDatabase(_database)
            .AddInterceptors(interceptors)
            .Options);

    private static Task SaveAsync(ShopDbContext db, Customer customer)
    {
        db.Customers.Add(customer);
        return db.SaveChangesAsync();
    }

    private async Task SendPendingAsync()
    {
        await using var db = CreateDb();
        await new OutboxProcessor(db, _dispatcher, NullLogger<OutboxProcessor>.Instance).SendPendingAsync();
    }

    private async Task<int> CountPendingAsync()
    {
        await using var db = CreateDb();
        return await db.OutboxMessages.CountAsync();
    }

    private class FakeDispatcher : IDomainEventDispatcher
    {
        public bool IsDown { get; set; }
        public List<DomainEvent> Sent { get; } = [];

        public Task Dispatch(DomainEvent domainEvent)
        {
            if (IsDown) throw new IOException("RabbitMQ is down");
            Sent.Add(domainEvent);
            return Task.CompletedTask;
        }
    }

    private class FailingSave : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            throw new DbUpdateException("Simulated failure");
    }
}
