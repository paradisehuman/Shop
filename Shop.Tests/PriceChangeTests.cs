using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Shop.Application.Services;
using Shop.Domain.Entities;
using Shop.Domain.Exceptions;
using Shop.Domain.ValueObjects;
using Shop.Infrastructure.DataAccess;
using Shop.Infrastructure.Repositories;

namespace Shop.Tests;

/// <summary>A basket holds the price of an item for as long as it holds its stock.</summary>
public class PriceChangeTests
{
    private readonly ShopDbContext _db;
    private readonly BasketService _baskets;
    private readonly CheckoutService _checkout;
    private readonly OrderService _orders;
    private readonly Guid _customer;

    public PriceChangeTests()
    {
        _db = new ShopDbContext(new DbContextOptionsBuilder<ShopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);
        var customers = new CustomerRepository(_db);
        var discounts = new DiscountRepository(_db);
        _baskets = new BasketService(new BasketRepository(_db), new ProductService(new ProductRepository(_db)), discounts,
            new DiscountService(discounts), customers);
        _orders = new OrderService(new OrderRepository(_db), customers, new ProductRepository(_db), new DiscountRepository(_db));
        _checkout = new CheckoutService(_baskets, _orders);

        var customer = new Customer("Test");
        _db.Add(customer);
        _db.SaveChanges();
        _customer = customer.Id;
    }

    [Fact]
    public async Task ReservedItem_Should_KeepItsPrice()
    {
        var lamp = await CreateProductAsync("Lamp", 100m);
        var basket = await CreateBasketAsync(lamp, 2);

        await SetPriceAsync(lamp, 150m);

        await ExpectPricesAsync(basket, unitPrice: 100m, total: 200m);
        await _checkout.CheckoutAsync(basket, _customer, TestAddress.Home);
        await ExpectOrderAsync(unitPrice: 100m, total: 200m);
    }

    [Fact]
    public async Task ReleasedItem_Should_FollowTheProductsPrice()
    {
        var lamp = await CreateProductAsync("Lamp", 100m);
        var basket = await CreateBasketAsync(lamp, 2);
        await ReleaseAsync(basket);

        await SetPriceAsync(lamp, 150m);
        await ExpectPricesAsync(basket, unitPrice: 150m, total: 300m);
        await SetPriceAsync(lamp, 80m);
        await ExpectPricesAsync(basket, unitPrice: 80m, total: 160m);

        await _checkout.CheckoutAsync(basket, _customer, TestAddress.Home);
        await SetPriceAsync(lamp, 500m);

        await ExpectOrderAsync(unitPrice: 80m, total: 160m);
        await ExpectPricesAsync(basket, unitPrice: 80m, total: 160m);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AddingMore_Should_MoveAllOfTheItemToTodaysPrice(bool released)
    {
        var lamp = await CreateProductAsync("Lamp", 100m);
        var basket = await CreateBasketAsync(lamp, 2);
        if (released) await ReleaseAsync(basket);
        await SetPriceAsync(lamp, 150m);

        await _baskets.AddItemToBasketAsync(basket, _customer, lamp.Id, 1);

        await ExpectPricesAsync(basket, unitPrice: 150m, total: 450m);
        await SetPriceAsync(lamp, 200m);
        await ExpectPricesAsync(basket, unitPrice: 150m, total: 450m);
    }

    [Fact]
    public async Task DiscountTotal_Should_StayTheSame()
    {
        var lamp = await CreateProductAsync("Lamp", 100m);
        await _checkout.CheckoutAsync(await CreateBasketAsync(lamp, 1), _customer, TestAddress.Home);
        await _checkout.CheckoutAsync(await CreateBasketAsync(lamp, 1), _customer, TestAddress.Home);

        await SetPriceAsync(lamp, 1000m);

        (await _orders.GetDiscountTotalAsync()).Should().Be(5m);
    }

    [Fact]
    public async Task Checkout_Should_BuyNothing_When_TheTotalIsNotTheExpectedOne()
    {
        var lamp = await CreateProductAsync("Lamp", 100m);
        var basket = await CreateBasketAsync(lamp, 2);
        await ReleaseAsync(basket);
        await SetPriceAsync(lamp, 150m);

        var act = () => _checkout.CheckoutAsync(basket, _customer, TestAddress.Home, expectedTotal: 200m);

        (await act.Should().ThrowAsync<BusinessRuleException>()).Which.Message.Should()
            .Be("The total has changed. Nothing was bought. Check the new total and try again.");
        _db.ChangeTracker.Clear();
        (await _db.Orders.AnyAsync()).Should().BeFalse();
        (await _db.Products.SingleAsync()).Stock.Quantity.Should().Be(10);
        await _checkout.CheckoutAsync(basket, _customer, TestAddress.Home, expectedTotal: 300m);
    }

    [Theory]
    [InlineData(10, 1, 10)] // 5% off 10 cents is 9.5
    [InlineData(1990, 1, 1891)] // 1890.5
    [InlineData(1250, 3, 3563)] // 3562.5
    public async Task Checkout_Should_CompareTotalsInWholeCents(int price, int quantity, int shown)
    {
        var lamp = await CreateProductAsync("Lamp", price / 100m);
        await _checkout.CheckoutAsync(await CreateBasketAsync(lamp, 1), _customer, TestAddress.Home); // earns the discount

        var act = async () => await _checkout.CheckoutAsync(await CreateBasketAsync(lamp, quantity), _customer, TestAddress.Home, shown / 100m);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task ProductOffSale_Should_StayBuyable_While_ItIsReserved()
    {
        var lamp = await CreateProductAsync("Lamp", 100m);
        var basket = await CreateBasketAsync(lamp, 1);
        lamp.PutOnSale(false);
        await _db.SaveChangesAsync();

        var addMore = () => _baskets.AddItemToBasketAsync(basket, _customer, lamp.Id, 1);

        (await addMore.Should().ThrowAsync<BusinessRuleException>()).Which.Message.Should().Be("Lamp is no longer on sale.");
        _db.ChangeTracker.Clear();
        (await _db.Products.SingleAsync()).Stock.Quantity.Should().Be(9);
        await _checkout.CheckoutAsync(basket, _customer, TestAddress.Home);
        await ExpectOrderAsync(unitPrice: 100m, total: 100m);
    }

    [Fact]
    public async Task ProductOffSale_Should_StopTheCheckout_When_ItIsNotReserved()
    {
        var lamp = await CreateProductAsync("Lamp", 100m);
        var basket = await CreateBasketAsync(lamp, 1);
        await ReleaseAsync(basket);
        lamp.PutOnSale(false);
        await _db.SaveChangesAsync();

        var act = () => _checkout.CheckoutAsync(basket, _customer, TestAddress.Home);

        (await act.Should().ThrowAsync<BusinessRuleException>()).Which.Message.Should().Contain("Lamp (no longer on sale)");
        (await _db.Orders.AnyAsync()).Should().BeFalse();
    }

    private async Task<Product> CreateProductAsync(string title, decimal price)
    {
        var product = new Product("picture", title, "Description", new Price(price), new Stock(10));
        _db.Add(product);
        await _db.SaveChangesAsync();
        return product;
    }

    private Task SetPriceAsync(Product product, decimal price)
    {
        product.Update(product.Picture, product.Title, product.Description, new Price(price));
        return _db.SaveChangesAsync();
    }

    private async Task<Guid> CreateBasketAsync(Product product, int quantity)
    {
        var basket = await _baskets.CreateBasketAsync(_customer);
        await _baskets.AddItemToBasketAsync(basket, _customer, product.Id, quantity);
        return basket;
    }

    private Task ReleaseAsync(Guid basket) => _baskets.ReleaseInactiveBasketAsync(basket, DateTimeOffset.UtcNow.AddMinutes(1));

    private async Task ExpectPricesAsync(Guid id, decimal unitPrice, decimal total)
    {
        var basket = await _db.Baskets.AsNoTracking().Include(b => b.Discount).Include(b => b.Items).ThenInclude(i => i.Product)
            .SingleAsync(b => b.Id == id);
        basket.Items.Single().UnitPrice.Value.Should().Be(unitPrice);
        basket.TotalPrice.Value.Should().Be(total);
    }

    private async Task ExpectOrderAsync(decimal unitPrice, decimal total)
    {
        var order = await _db.Orders.AsNoTracking().Include(o => o.Items).SingleAsync();
        order.Items.Single().UnitPrice.Value.Should().Be(unitPrice);
        order.TotalPrice.Value.Should().Be(total);
    }
}
