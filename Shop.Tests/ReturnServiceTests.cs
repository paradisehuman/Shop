using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Shop.Application.Services;
using Shop.Domain.Entities;
using Shop.Domain.Enums;
using Shop.Domain.Exceptions;
using Shop.Domain.ValueObjects;
using Shop.Infrastructure.DataAccess;
using Shop.Infrastructure.Repositories;

namespace Shop.Tests;

/// <summary>What a return changes besides itself. Runs the real services and repositories on EF Core's in-memory provider.</summary>
public class ReturnServiceTests
{
    private readonly DbContextOptions<ShopDbContext> _options =
        new DbContextOptionsBuilder<ShopDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;

    [Fact]
    public async Task Receiving_Should_ChangeTheReturnTheStockAndTheDiscount_InOneSave()
    {
        var customer = await AddCustomerAsync();
        var lamp = await AddProductAsync(100m);
        var order = await BuyAndShipAsync(customer, (lamp, 3));
        await using (var db = Open())
        {
            (await db.Products.SingleAsync()).PutOnSale(false);
            await db.SaveChangesAsync();
        }

        var parcel = await RegisterAsync(order, customer, (lamp, 3));
        await using (var db = Open())
        {
            var saves = 0;
            db.SavedChanges += (_, _) => saves++;
            await CreateReturns(db).ReceiveAsync(order, parcel, new Dictionary<Guid, int> { [lamp] = 2 });
            saves.Should().Be(1);
        }

        await using var after = Open();
        (await after.Products.SingleAsync()).Should().BeEquivalentTo(new { IsOnSale = false, Stock = new { Quantity = 9 } });
        (await after.Discounts.SingleAsync()).Status.Should().Be(DiscountStatus.TakenBack);
        var saved = await after.OrderReturns.SingleAsync();
        // Not Arrived: that would mean that the payment was not loaded, and the money would stay.
        saved.Status.Should().Be(ReturnStatus.Refunding);
        saved.Amount!.Value.Should().Be(300m);
        (await after.Payments.SingleAsync()).Status.Should().Be(PaymentStatus.Completed);
    }

    [Fact]
    public async Task APartialReturn_Should_KeepTheDiscount_UntilTheRestIsBackToo()
    {
        var customer = await AddCustomerAsync();
        var (lamp, mug) = (await AddProductAsync(100m), await AddProductAsync(10m));
        var order = await BuyAndShipAsync(customer, (lamp, 2), (mug, 1));

        await ReturnAsync(order, customer, (lamp, 2));
        (await WaitingDiscountsAsync(customer)).Should().Be(1);

        // Only registered, so the customer still has it.
        var rest = await RegisterAsync(order, customer, (mug, 1));
        (await WaitingDiscountsAsync(customer)).Should().Be(1);

        await ReceiveAsync(order, rest);
        (await WaitingDiscountsAsync(customer)).Should().Be(0);
    }

    [Fact]
    public async Task ARefusedStep_Should_ChangeNothing()
    {
        var customer = await AddCustomerAsync();
        var lamp = await AddProductAsync(100m);
        var order = await BuyAndShipAsync(customer, (lamp, 1));
        var parcel = await RegisterAsync(order, customer, (lamp, 1));

        await using (var db = Open())
        {
            await CreateReturns(db).Awaiting(r => r.ReceiveAsync(order, parcel, new Dictionary<Guid, int> { [lamp] = 2 }))
                .Should().ThrowAsync<BusinessRuleException>();
            await db.SaveChangesAsync(); // whatever is still tracked
        }

        await using var after = Open();
        (await after.Products.SingleAsync()).Stock.Quantity.Should().Be(9);
        (await WaitingDiscountsAsync(customer)).Should().Be(1);
        (await after.OrderReturns.SingleAsync()).Status.Should().Be(ReturnStatus.Expected);
    }

    [Fact]
    public async Task WithdrawingAndClosing_Should_BeSaved_AndMoveNothing()
    {
        var customer = await AddCustomerAsync();
        var lamp = await AddProductAsync(100m);
        var order = await BuyAndShipAsync(customer, (lamp, 1));

        var first = await RegisterAsync(order, customer, (lamp, 1));
        await using (var db = Open()) await CreateReturns(db).WithdrawAsync(order, customer, first);
        var second = await RegisterAsync(order, customer, (lamp, 1));
        await using (var db = Open()) await CreateReturns(db).CloseAsync(order, second);

        await using var after = Open();
        (await after.OrderReturns.OrderBy(r => r.CreatedAt).Select(r => r.Status).ToListAsync())
            .Should().Equal(ReturnStatus.Withdrawn, ReturnStatus.Closed);
        (await after.Products.SingleAsync()).Stock.Quantity.Should().Be(9);
        (await WaitingDiscountsAsync(customer)).Should().Be(1);
    }

    [Fact]
    public async Task SomeoneElsesOrder_Should_LookUnknown()
    {
        var (sara, omar) = (await AddCustomerAsync(), await AddCustomerAsync());
        var lamp = await AddProductAsync(100m);
        var order = await BuyAndShipAsync(sara, (lamp, 1));
        var parcel = await RegisterAsync(order, sara, (lamp, 1));
        await using var db = Open();
        var returns = CreateReturns(db);

        foreach (var id in new[] { order, Guid.NewGuid() })
        {
            foreach (var step in new Func<Task>[] { () => returns.RegisterAsync(id, omar, [(lamp, 1)]), () => returns.WithdrawAsync(id, omar, parcel) })
            {
                await step.Should().ThrowAsync<NotFoundException>().WithMessage("Order not found.");
            }
        }

        (await db.OrderReturns.AsNoTracking().SingleAsync()).Status.Should().Be(ReturnStatus.Expected);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // from before the shop took payments
    public async Task TheDiscountTotal_Should_LeaveOutReturnedItems(bool hasPayment)
    {
        var customer = await AddCustomerAsync();
        var (mug, lamp) = (await AddProductAsync(20m), await AddProductAsync(60m));
        var order = await AddShippedOrderAsync(customer, paid: 95m, hasPayment, (mug, 2), (lamp, 1));
        (await DiscountTotalAsync()).Should().Be(5m);

        var parcel = await RegisterAsync(order, customer, (mug, 1));
        (await DiscountTotalAsync()).Should().Be(5m); // it has not arrived
        await ReceiveAsync(order, parcel);
        (await DiscountTotalAsync()).Should().Be(4m);

        await ReturnAsync(order, customer, (mug, 1), (lamp, 1));
        (await DiscountTotalAsync()).Should().Be(0m);
    }

    private ShopDbContext Open() => new(_options);

    private static ReturnService CreateReturns(ShopDbContext db) =>
        new(new OrderRepository(db), new ProductRepository(db), new DiscountRepository(db));

    // Each step has its own DbContext, like a request.

    private async Task<Guid> RegisterAsync(Guid order, Guid customer, params (Guid Product, int Quantity)[] items)
    {
        await using var db = Open();
        return await CreateReturns(db).RegisterAsync(order, customer, items);
    }

    private async Task ReceiveAsync(Guid order, Guid parcel)
    {
        await using var db = Open();
        await CreateReturns(db).ReceiveAsync(order, parcel, new Dictionary<Guid, int>());
    }

    private async Task ReturnAsync(Guid order, Guid customer, params (Guid Product, int Quantity)[] items) =>
        await ReceiveAsync(order, await RegisterAsync(order, customer, items));

    private async Task<decimal> DiscountTotalAsync()
    {
        await using var db = Open();
        return await new OrderRepository(db).GetDiscountTotalAsync();
    }

    private async Task<int> WaitingDiscountsAsync(Guid customer)
    {
        await using var db = Open();
        return await db.Discounts.CountAsync(d => d.CustomerId == customer && d.Status == DiscountStatus.Active);
    }

    private async Task<Guid> AddCustomerAsync()
    {
        await using var db = Open();
        var customer = db.Customers.Add(new Customer("Test")).Entity;
        await db.SaveChangesAsync();
        return customer.Id;
    }

    private async Task<Guid> AddProductAsync(decimal price)
    {
        await using var db = Open();
        var product = db.Products.Add(new Product("picture", "Product", "Description", new Price(price), new Stock(10))).Entity;
        await db.SaveChangesAsync();
        return product.Id;
    }

    private async Task<Guid> BuyAndShipAsync(Guid customer, params (Guid Product, int Quantity)[] items)
    {
        await using var db = Open();
        var baskets = new BasketService(new BasketRepository(db), new ProductService(new ProductRepository(db)), new CustomerRepository(db));
        var basket = await baskets.CreateBasketAsync(customer);
        foreach (var (product, quantity) in items) await baskets.AddItemToBasketAsync(basket, customer, product, quantity);
        await Purchases.BuyAsync(db, basket, customer);

        var order = await db.Orders.SingleAsync();
        order.Ship();
        await db.SaveChangesAsync();
        return order.Id;
    }

    private async Task<Guid> AddShippedOrderAsync(Guid customer, decimal paid, bool hasPayment, params (Guid Product, int Quantity)[] items)
    {
        await using var db = Open();
        var basket = new Basket(customer);
        foreach (var (product, quantity) in items) basket.AddItem(await db.Products.SingleAsync(p => p.Id == product), quantity).Reserve();
        var payment = hasPayment ? new Payment(customer, basket.Id, new Price(paid), TestAddress.Home, DateTimeOffset.UtcNow) : null;
        payment?.Complete();
        var order = new Order(customer, basket.Items, new Price(paid), TestAddress.Home, payment: payment);
        order.Ship();
        db.Add(order);
        await db.SaveChangesAsync();
        return order.Id;
    }
}
