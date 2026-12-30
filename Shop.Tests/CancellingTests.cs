using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Shop.Application.Services;
using Shop.Domain.Entities;
using Shop.Domain.Enums;
using Shop.Domain.Events.Order;
using Shop.Domain.Exceptions;
using Shop.Domain.ValueObjects;
using Shop.Infrastructure.DataAccess;
using Shop.Infrastructure.Repositories;

namespace Shop.Tests;

/// <summary>What cancelling gives back. Runs the real services and repositories on EF Core's in-memory provider.</summary>
public class CancellingTests
{
    private readonly ShopDbContext _db;
    private readonly BasketService _baskets;
    private readonly TestPayments _provider = new();
    private readonly OrderService _orders;

    public CancellingTests()
    {
        _db = new ShopDbContext(new DbContextOptionsBuilder<ShopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

        var (discounts, products, customers) = (new DiscountRepository(_db), new ProductRepository(_db), new CustomerRepository(_db));
        _baskets = new BasketService(new BasketRepository(_db), new ProductService(products), customers);
        _orders = new OrderService(new OrderRepository(_db), customers, products, discounts);
    }

    [Fact]
    public void AnOrder_Should_BeCancelledOnce_AndNotShippedAfterwards()
    {
        var order = NewOrder();

        order.Cancel();

        order.CancelledAt.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromSeconds(5));
        order.DomainEvents.Should().ContainSingle().Which.Should().BeOfType<OrderCancelledEvent>()
            .Which.OrderId.Should().Be(order.Id);
        order.Invoking(o => o.Cancel()).Should().Throw<BusinessRuleException>().WithMessage("This order is already cancelled.");
        order.Invoking(o => o.Ship()).Should().Throw<BusinessRuleException>().WithMessage("This order is cancelled.");
        order.ShippedAt.Should().BeNull();
        order.DomainEvents.Should().ContainSingle();
    }

    [Fact]
    public void AShippedOrder_Should_NotBeCancelled()
    {
        var order = NewOrder();
        order.Ship();

        order.Invoking(o => o.Cancel()).Should().Throw<BusinessRuleException>()
            .WithMessage("This order is already shipped and can't be cancelled.");

        order.CancelledAt.Should().BeNull();
    }

    [Fact]
    public async Task Cancelling_Should_ReturnAllStockAndTheMoney_InOneSave_AlsoForProductsOffSale()
    {
        var customer = await AddCustomerAsync();
        var (lamp, mug) = (await AddProductAsync(100m), await AddProductAsync(10m));
        var order = await BuyAsync(customer, (lamp, 3), (mug, 2));
        lamp.PutOnSale(false);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        var saves = 0;
        _db.SavedChanges += (_, _) => saves++;

        await _orders.CancelAsync(order.Id, customer);

        saves.Should().Be(1);
        _db.ChangeTracker.Clear();
        (await _db.Products.Select(p => p.Stock.Quantity).ToListAsync()).Should().Equal(10, 10);
        (await _db.Products.SingleAsync(p => p.Id == lamp.Id)).IsOnSale.Should().BeFalse();
        var cancelled = await _orders.GetOrderAsync(order.Id, customer);
        cancelled.CancelledAt.Should().NotBeNull();
        cancelled.Payment!.Status.Should().Be(PaymentStatus.Returning);
    }

    [Fact]
    public async Task AnOrderWithoutAPayment_Should_BeCancelled()
    {
        var customer = await AddCustomerAsync();
        var order = await BuyAsync(customer, (await AddProductAsync(0m), 1));
        order.Payment.Should().BeNull();

        await _orders.CancelAsync(order.Id, customer);

        (await _orders.GetOrderAsync(order.Id, customer)).CancelledAt.Should().NotBeNull();
        (await _db.Payments.AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task ARefusedCancellation_Should_ChangeNothing()
    {
        var customer = await AddCustomerAsync();
        var lamp = await AddProductAsync(100m);
        var order = await BuyAsync(customer, (lamp, 3));
        await _orders.ShipAsync(order.Id);
        _db.ChangeTracker.Clear();

        await _orders.Awaiting(o => o.CancelAsync(order.Id, customer)).Should().ThrowAsync<BusinessRuleException>();

        await _db.SaveChangesAsync(); // whatever is still tracked
        _db.ChangeTracker.Clear();
        (await _db.Products.SingleAsync()).Stock.Quantity.Should().Be(7);
        (await WaitingDiscountsAsync(customer)).Should().Be(1);
        (await _db.Payments.SingleAsync()).Status.Should().Be(PaymentStatus.Completed);
    }

    /// <summary>
    /// Every purchase gives a discount for the next one. The steps are "buy", or the number of the order to cancel.
    /// "pay" checks out and leaves the payment open, and "finish" pays it. With an "r", the order is shipped and returned instead,
    /// and with an "h" only one of its two items.
    /// Whatever the order of the steps, a discount waits exactly if one purchase without a discount is left, and the money goes
    /// back exactly for the cancelled orders. A returned order has a refund of its own.
    /// </summary>
    [Theory]
    [InlineData("buy 1", 0)]
    [InlineData("buy 1 buy", 1)] // the second one costs the full price
    [InlineData("buy buy", 1)]
    [InlineData("buy buy 2", 1)]
    [InlineData("buy buy 1", 0)] // the second one keeps its discount, so none is left
    [InlineData("buy buy 1 2", 0)]
    [InlineData("buy buy 2 1", 0)]
    [InlineData("buy buy 1 buy", 1)]
    [InlineData("buy buy 1 buy 2", 1)]
    [InlineData("buy buy 1 buy 3", 0)]
    [InlineData("buy buy buy 2 1 3", 0)]
    [InlineData("buy pay finish", 1)]
    [InlineData("buy pay 1 finish", 0)] // the second one keeps its price, and none is left
    [InlineData("buy pay 1 finish 2", 0)]
    [InlineData("buy buy pay 1 finish", 0)]
    [InlineData("buy buy pay 2 finish", 1)]
    [InlineData("buy pay 1 finish buy", 1)]
    [InlineData("buy r1", 0)]
    [InlineData("buy buy r1", 0)]
    [InlineData("buy buy r2", 1)]
    [InlineData("buy buy r1 r2", 0)]
    [InlineData("buy buy 2 r1", 0)]
    [InlineData("buy buy r1 buy", 1)]
    [InlineData("buy pay r1 finish", 0)]
    [InlineData("buy h1", 1)] // one item gives the same discount
    [InlineData("buy h1 h1", 0)]
    [InlineData("buy buy h1", 1)]
    [InlineData("buy buy h1 h1", 0)]
    [InlineData("buy buy h2 h2", 1)]
    [InlineData("buy buy h1 2", 1)]
    [InlineData("buy h1 buy h1", 0)]
    [InlineData("buy h1 buy h1 buy", 1)]
    [InlineData("buy h1 pay h1 finish", 0)]
    public async Task Cancelling_Should_LeaveTheDiscountsThatWereEarned(string steps, int waiting)
    {
        var customer = await AddCustomerAsync();
        var lamp = await AddProductAsync(50m); // every order has two
        var bought = new List<Order>();

        foreach (var step in steps.Split(' '))
        {
            if (step == "buy")
            {
                var hasDiscount = await WaitingDiscountsAsync(customer) == 1;
                bought.Add(await BuyAsync(customer, (lamp, 2)));
                bought[^1].TotalPrice.Value.Should().Be(hasDiscount ? 95m : 100m);
            }
            else if (step == "pay")
            {
                await Purchases.CreateCheckout(_db, _provider)
                    .CheckoutAsync(await FillBasketAsync(customer, (lamp, 2)), customer, TestAddress.Home, expectedTotal: 95m);
            }
            else if (step == "finish")
            {
                var id = (await _db.Payments.SingleAsync(p => p.Status == PaymentStatus.Open)).Id;
                _provider.Pay(id);
                (await Purchases.CreatePayments(_db, _provider).CheckAsync(id, customer)).Status.Should().Be(PaymentStatus.Completed);
                bought.Add(await _db.Orders.AsNoTracking().SingleAsync(o => o.Payment!.Id == id));
                bought[^1].TotalPrice.Value.Should().Be(95m);
            }
            else if (step[0] is 'r' or 'h')
            {
                var order = bought[int.Parse(step[1..]) - 1].Id;
                if ((await _orders.GetOrderAsync(order, customer)).ShippedAt == null) await _orders.ShipAsync(order);
                var returns = new ReturnService(new OrderRepository(_db), new ProductRepository(_db), new DiscountRepository(_db));
                var parcel = await returns.RegisterAsync(order, customer, [(lamp.Id, step[0] == 'r' ? 2 : 1)]);
                await returns.ReceiveAsync(order, parcel, new Dictionary<Guid, int>());
            }
            else await _orders.CancelAsync(bought[int.Parse(step) - 1].Id, customer);
        }

        (await WaitingDiscountsAsync(customer)).Should().Be(waiting);
        _db.ChangeTracker.Clear();
        var left = (await _orders.GetCustomerOrdersAsync(customer)).Where(o => o.CancelledAt == null && !o.IsReturned).ToList();
        left.Count(o => o.TotalPrice.Value == 100m).Should().Be(waiting);
        // Half of the $5.00 for each item that the customer kept.
        (await _orders.GetDiscountTotalAsync()).Should().Be(left.Where(o => o.TotalPrice.Value == 95m).Sum(o => 2.5m * (2 - o.Returns.Count)));
        (await _orders.GetCustomerOrdersAsync(customer)).Should().OnlyContain(o =>
            o.Payment!.Status == (o.CancelledAt == null ? PaymentStatus.Completed : PaymentStatus.Returning));
    }

    [Fact]
    public async Task ADiscountThatRoundsToNothing_Should_StillCountAsUsed()
    {
        var customer = await AddCustomerAsync();
        var sticker = await AddProductAsync(0.05m);
        await BuyAsync(customer, (sticker, 1));
        var second = await BuyAsync(customer, (sticker, 1));

        await _orders.CancelAsync(second.Id, customer);

        (await WaitingDiscountsAsync(customer)).Should().Be(1);
    }

    [Fact]
    public async Task AnotherCustomersDiscount_Should_Stay()
    {
        var (sara, omar) = (await AddCustomerAsync(), await AddCustomerAsync());
        var lamp = await AddProductAsync(100m);
        await BuyAsync(omar, (lamp, 1));
        var order = await BuyAsync(sara, (lamp, 1));

        await _orders.CancelAsync(order.Id, customerId: null); // the admin

        (await WaitingDiscountsAsync(sara)).Should().Be(0);
        (await WaitingDiscountsAsync(omar)).Should().Be(1);
    }

    [Fact]
    public async Task SomeoneElsesOrder_Should_LookUnknown()
    {
        var (sara, omar) = (await AddCustomerAsync(), await AddCustomerAsync());
        var order = await BuyAsync(sara, (await AddProductAsync(100m), 1));

        foreach (var id in new[] { order.Id, Guid.NewGuid() })
        {
            await _orders.Awaiting(o => o.CancelAsync(id, omar)).Should().ThrowAsync<NotFoundException>().WithMessage("Order not found.");
        }

        (await _orders.GetOrderAsync(order.Id, sara)).CancelledAt.Should().BeNull();
    }

    private static Order NewOrder()
    {
        var order = new Order(Guid.NewGuid(), [], new Price(0), TestAddress.Home);
        order.ClearDomainEvents();
        return order;
    }

    private Task<int> WaitingDiscountsAsync(Guid customer) =>
        _db.Discounts.CountAsync(d => d.CustomerId == customer && d.Status == DiscountStatus.Active);

    private async Task<Guid> AddCustomerAsync()
    {
        var customer = _db.Customers.Add(new Customer("Test")).Entity;
        await _db.SaveChangesAsync();
        return customer.Id;
    }

    private async Task<Product> AddProductAsync(decimal price)
    {
        var product = _db.Products.Add(new Product("picture", "Product", "Description", new Price(price), new Stock(10))).Entity;
        await _db.SaveChangesAsync();
        return product;
    }

    private async Task<Order> BuyAsync(Guid customer, params (Product Product, int Quantity)[] items)
    {
        var before = await _db.Orders.Select(o => o.Id).ToListAsync();
        await Purchases.BuyAsync(_db, await FillBasketAsync(customer, items), customer);
        return await _db.Orders.AsNoTracking().SingleAsync(o => !before.Contains(o.Id));
    }

    private async Task<Guid> FillBasketAsync(Guid customer, params (Product Product, int Quantity)[] items)
    {
        var basket = await _baskets.CreateBasketAsync(customer);
        foreach (var (product, quantity) in items) await _baskets.AddItemToBasketAsync(basket, customer, product.Id, quantity);
        return basket;
    }
}
