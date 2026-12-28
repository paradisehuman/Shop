using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Shop.Application.Services;
using Shop.Domain.Entities;
using Shop.Domain.Exceptions;
using Shop.Domain.ValueObjects;
using Shop.Infrastructure.DataAccess;
using Shop.Infrastructure.Repositories;

namespace Shop.Tests;

/// <summary>Changing how many of an item are in a basket, and what that does to its stock and price.</summary>
public class BasketQuantityTests
{
    private readonly ShopDbContext _db;
    private readonly BasketService _baskets;
    private readonly CheckoutService _checkout;
    private readonly Guid _customer;

    public BasketQuantityTests()
    {
        _db = new ShopDbContext(new DbContextOptionsBuilder<ShopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);
        var customers = new CustomerRepository(_db);
        var discounts = new DiscountRepository(_db);
        _baskets = new BasketService(new BasketRepository(_db), new ProductService(new ProductRepository(_db)), discounts,
            new DiscountService(discounts), customers);
        _checkout = new CheckoutService(_baskets, new OrderService(new OrderRepository(_db), customers, new ProductRepository(_db), new DiscountRepository(_db)));

        var customer = new Customer("Test");
        _db.Add(customer);
        _db.SaveChanges();
        _customer = customer.Id;
    }

    [Fact]
    public async Task Fewer_Should_ReturnTheStock_And_KeepThePrice()
    {
        var basket = await CreateBasketAsync(quantity: 5, left: 0);
        await ChangeProductAsync(p => p.Update(p.Picture, p.Title, p.Description, new Price(150m)));
        var saves = 0;
        _db.SavedChanges += (_, _) => saves++;

        await _baskets.ChangeQuantityAsync(basket, _customer, await LampAsync(), 2);

        saves.Should().Be(1);
        await ExpectAsync(basket, quantity: 2, left: 3, unitPrice: 100m, isReserved: true);
    }

    [Theory]
    [InlineData(false, 7)]
    [InlineData(true, 5)] // the whole item is taken again, not only the new part
    public async Task More_Should_TakeTheStock_And_MoveAllToTodaysPrice(bool released, int left)
    {
        var basket = await CreateBasketAsync(quantity: 2, left: 10);
        if (released)
        {
            await ReleaseAsync(basket);
            await ChangeProductAsync(p => p.ChangeStock(-2));
        }
        await ChangeProductAsync(p => p.Update(p.Picture, p.Title, p.Description, new Price(150m)));

        await _baskets.ChangeQuantityAsync(basket, _customer, await LampAsync(), 5);

        await ExpectAsync(basket, quantity: 5, left, unitPrice: 150m, isReserved: true);
    }

    [Theory]
    [InlineData(false, 1, "You can have at most 3 of Lamp.")] // one is left, and two are in the basket
    [InlineData(false, 0, "You can have at most 2 of Lamp.")]
    [InlineData(true, 1, "You can have at most 1 of Lamp.")]
    [InlineData(true, 0, "Lamp is sold out.")]
    public async Task TooMany_Should_SayHowManyThereAre_And_ChangeNothing(bool released, int left, string message)
    {
        var basket = await CreateBasketAsync(quantity: 2, left);
        if (released)
        {
            await ReleaseAsync(basket);
            await ChangeProductAsync(p => p.ChangeStock(-2));
        }
        var lamp = await LampAsync();

        var act = () => _baskets.ChangeQuantityAsync(basket, _customer, lamp, 4);

        (await act.Should().ThrowAsync<BusinessRuleException>()).Which.Message.Should().Be(message);
        await ExpectAsync(basket, quantity: 2, left, unitPrice: 100m, isReserved: !released);
    }

    [Fact]
    public async Task FewerOfAReleasedItem_Should_LetTheCustomerBuyWhatIsLeft()
    {
        var basket = await CreateBasketAsync(quantity: 5, left: 0);
        await ReleaseAsync(basket);
        await ChangeProductAsync(p => p.ChangeStock(-3));

        await _baskets.ChangeQuantityAsync(basket, _customer, await LampAsync(), 2);

        await ExpectAsync(basket, quantity: 2, left: 2, unitPrice: 100m, isReserved: false);
        await _checkout.CheckoutAsync(basket, _customer, TestAddress.Home);
        await ExpectAsync(basket, quantity: 2, left: 0, unitPrice: 100m, isReserved: true);
    }

    [Fact]
    public async Task ItemOffSale_Should_OnlyGoDown()
    {
        var basket = await CreateBasketAsync(quantity: 3, left: 5);
        await ChangeProductAsync(p => p.PutOnSale(false));
        var lamp = await LampAsync();

        var more = () => _baskets.ChangeQuantityAsync(basket, _customer, lamp, 4);

        (await more.Should().ThrowAsync<BusinessRuleException>()).Which.Message.Should().Be("Lamp is no longer on sale.");
        await ExpectAsync(basket, quantity: 3, left: 5, unitPrice: 100m, isReserved: true);
        await _baskets.ChangeQuantityAsync(basket, _customer, lamp, 1);
        await ExpectAsync(basket, quantity: 1, left: 7, unitPrice: 100m, isReserved: true);
    }

    [Fact]
    public async Task TheSameNumberAgain_Should_ChangeNothing()
    {
        var basket = await CreateBasketAsync(quantity: 1, left: 9);
        var lamp = await LampAsync();
        await _baskets.ChangeQuantityAsync(basket, _customer, lamp, 3);
        await ChangeProductAsync(p => p.Update(p.Picture, p.Title, p.Description, new Price(150m)));

        await _baskets.ChangeQuantityAsync(basket, _customer, lamp, 3);

        await ExpectAsync(basket, quantity: 3, left: 7, unitPrice: 100m, isReserved: true);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task LessThanOne_Should_BeRefused(int quantity)
    {
        var basket = await CreateBasketAsync(quantity: 2, left: 5);
        var lamp = await LampAsync();

        var act = () => _baskets.ChangeQuantityAsync(basket, _customer, lamp, quantity);

        (await act.Should().ThrowAsync<BusinessRuleException>()).Which.Message.Should().Be("Quantity must be greater than zero.");
        await ExpectAsync(basket, quantity: 2, left: 5, unitPrice: 100m, isReserved: true);
    }

    [Fact]
    public async Task ItemThatIsNotInTheBasket_Should_NotBeFound()
    {
        var basket = await CreateBasketAsync(quantity: 2, left: 5);

        var act = () => _baskets.ChangeQuantityAsync(basket, _customer, Guid.NewGuid(), 1);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Message.Should().Be("Item not found in the basket.");
    }

    [Fact]
    public async Task CompletedBasket_Should_StayAsItIs()
    {
        var basket = await CreateBasketAsync(quantity: 2, left: 5);
        await _checkout.CheckoutAsync(basket, _customer, TestAddress.Home);
        var lamp = await LampAsync();

        var act = () => _baskets.ChangeQuantityAsync(basket, _customer, lamp, 1);

        (await act.Should().ThrowAsync<BusinessRuleException>()).Which.Message.Should().Be("Cannot change a completed basket.");
        await ExpectAsync(basket, quantity: 2, left: 5, unitPrice: 100m, isReserved: true);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task ANewNumber_Should_RestartTheClock(int quantity)
    {
        var basket = await CreateBasketAsync(quantity: 2, left: 5);
        var before = DateTimeOffset.UtcNow;

        await _baskets.ChangeQuantityAsync(basket, _customer, await LampAsync(), quantity);

        _db.ChangeTracker.Clear();
        (await _db.Baskets.SingleAsync()).LastChangedAt.Should().BeOnOrAfter(before);
    }

    /// <summary>A basket with some lamps for 100 each, and the given number left in stock.</summary>
    private async Task<Guid> CreateBasketAsync(int quantity, int left)
    {
        var lamp = new Product("picture", "Lamp", "Description", new Price(100m), new Stock(quantity + left));
        _db.Add(lamp);
        await _db.SaveChangesAsync();
        var basket = await _baskets.CreateBasketAsync(_customer);
        await _baskets.AddItemToBasketAsync(basket, _customer, lamp.Id, quantity);
        return basket;
    }

    private Task ReleaseAsync(Guid basket) => _baskets.ReleaseInactiveBasketAsync(basket, DateTimeOffset.UtcNow.AddMinutes(1));

    private async Task ChangeProductAsync(Action<Product> change)
    {
        change(await _db.Products.SingleAsync());
        await _db.SaveChangesAsync();
    }

    private Task<Guid> LampAsync() => _db.Products.Select(p => p.Id).SingleAsync();

    // Reads what was saved, not what a failed change left in memory.
    private async Task ExpectAsync(Guid id, int quantity, int left, decimal unitPrice, bool isReserved)
    {
        _db.ChangeTracker.Clear();
        var item = (await _db.Baskets.Include(b => b.Items).ThenInclude(i => i.Product).SingleAsync(b => b.Id == id)).Items.Single();
        item.Quantity.Should().Be(quantity);
        item.Product.Stock.Quantity.Should().Be(left);
        item.UnitPrice.Value.Should().Be(unitPrice);
        item.IsReserved.Should().Be(isReserved);
    }
}
