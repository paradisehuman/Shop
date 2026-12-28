using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Shop.Application.Services;
using Shop.Domain.Entities;
using Shop.Domain.Enums;
using Shop.Domain.Exceptions;
using Shop.Infrastructure.DataAccess;
using Shop.Infrastructure.Repositories;

namespace Shop.Tests;

/// <summary>Runs the real services and repositories against EF Core's in-memory provider.</summary>
public class CheckoutDiscountTests
{
    private readonly ShopDbContext _db;
    private readonly ProductService _products;
    private readonly BasketService _baskets;
    private readonly CheckoutService _checkout;
    private readonly OrderService _orders;

    public CheckoutDiscountTests()
    {
        _db = new ShopDbContext(new DbContextOptionsBuilder<ShopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

        var discountRepository = new DiscountRepository(_db);
        _products = new ProductService(new ProductRepository(_db));
        var customerRepository = new CustomerRepository(_db);
        _baskets = new BasketService(new BasketRepository(_db), _products, discountRepository,
            new DiscountService(discountRepository), customerRepository);
        _orders = new OrderService(new OrderRepository(_db), customerRepository, new ProductRepository(_db), new DiscountRepository(_db));
        _checkout = new CheckoutService(_baskets, _orders);
    }

    [Fact]
    public async Task SecondPurchase_Should_GetFivePercentDiscount()
    {
        var (product, customer) = await SeedAsync();

        var first = await BuyAsync(product, customer, 1);
        var second = await BuyAsync(product, customer, 2);

        first.TotalPrice.Value.Should().Be(100m);
        second.TotalPrice.Value.Should().Be(190m);
        (await _orders.GetDiscountTotalAsync()).Should().Be(10m);
        (await _db.Discounts.CountAsync(d => d.Status == DiscountStatus.Used)).Should().Be(1);
        (await _db.Discounts.CountAsync(d => d.Status == DiscountStatus.Active)).Should().Be(1);
    }

    [Fact]
    public async Task DiscountTotal_Should_BeZero_When_NothingWasBought()
    {
        (await _orders.GetDiscountTotalAsync()).Should().Be(0m);
    }

    [Fact]
    public async Task Checkout_Should_SaveOrder()
    {
        var (product, customer) = await SeedAsync();

        var before = DateTimeOffset.UtcNow;
        await BuyAsync(product, customer, 2);
        var after = DateTimeOffset.UtcNow;

        _db.ChangeTracker.Clear();
        var order = (await _orders.GetCustomerOrdersAsync(customer.Id)).Should().ContainSingle().Subject;
        (await _orders.GetOrderAsync(order.Id, customer.Id)).Items.Should().HaveCount(1);
        order.CustomerId.Should().Be(customer.Id);
        order.TotalPrice.Value.Should().Be(200m);
        order.CreatedAt.Should().BeOnOrAfter(before).And.BeOnOrBefore(after);
        order.CreatedAt.Offset.Should().Be(TimeSpan.Zero);
        var item = order.Items.Should().ContainSingle().Subject;
        item.ProductId.Should().Be(product.Id);
        item.UnitPrice.Value.Should().Be(100m);
        item.Quantity.Should().Be(2);
    }

    [Fact]
    public async Task CustomerOrders_Should_ShowTheNewestFirst()
    {
        var (product, customer) = await SeedAsync();

        for (var quantity = 1; quantity <= 3; quantity++) await BuyAsync(product, customer, quantity);

        var orders = await _orders.GetCustomerOrdersAsync(customer.Id);
        orders.Select(o => o.Items.Single().Quantity).Should().Equal(3, 2, 1);
    }

    [Fact]
    public async Task Create_Should_ReturnSavedIds()
    {
        var productId = await _products.CreateProductAsync("picture", "Product", "Description", 100m, 10);
        var customer = _db.Customers.Add(new Customer("Test")).Entity;
        await _db.SaveChangesAsync();
        var basketId = await _baskets.CreateBasketAsync(customer.Id);

        _db.ChangeTracker.Clear();
        (await _db.Products.SingleAsync()).Id.Should().Be(productId);
        (await _db.Baskets.SingleAsync()).Id.Should().Be(basketId);
    }

    [Fact]
    public async Task LoadingBasket_Should_NotRaiseCreatedEventAgain()
    {
        var (_, customer) = await SeedAsync();
        await _baskets.CreateBasketAsync(customer.Id);

        _db.ChangeTracker.Clear();
        (await _db.Baskets.SingleAsync()).DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public async Task Checkout_Should_SaveEverythingAtOnce()
    {
        var (product, customer) = await SeedAsync();
        await BuyAsync(product, customer, 1);
        var basket = await CreateBasketAsync(customer);
        await _baskets.AddItemToBasketAsync(basket.Id, customer.Id, product.Id, 1);
        var saves = 0;
        _db.SavedChanges += (_, _) => saves++;

        await _checkout.CheckoutAsync(basket.Id, customer.Id, TestAddress.Home);

        saves.Should().Be(1);
    }

    [Fact]
    public async Task ChangingBasket_Should_SaveBasketAndStockAtOnce()
    {
        var (product, customer) = await SeedAsync();
        var basket = await CreateBasketAsync(customer);
        var saves = 0;
        _db.SavedChanges += (_, _) => saves++;

        await _baskets.AddItemToBasketAsync(basket.Id, customer.Id, product.Id, 1);
        saves.Should().Be(1);

        await _baskets.RemoveItemFromBasketAsync(basket.Id, customer.Id, product.Id);
        saves.Should().Be(2);
    }

    [Fact]
    public async Task Checkout_Should_RejectEmptyBasket()
    {
        var (_, customer) = await SeedAsync();
        var basket = await CreateBasketAsync(customer);

        var act = () => _checkout.CheckoutAsync(basket.Id, customer.Id, TestAddress.Home);

        await act.Should().ThrowAsync<BusinessRuleException>();
    }

    [Fact]
    public async Task UnknownIds_Should_BeReportedAsNotFound()
    {
        var (product, customer) = await SeedAsync();
        var basket = await CreateBasketAsync(customer);
        var unknown = Guid.NewGuid();

        Func<Task>[] calls =
        [
            () => _baskets.CreateBasketAsync(unknown),
            () => _baskets.AddItemToBasketAsync(unknown, customer.Id, product.Id, 1),
            () => _baskets.AddItemToBasketAsync(basket.Id, customer.Id, unknown, 1),
            () => _baskets.RemoveItemFromBasketAsync(basket.Id, customer.Id, unknown),
            () => _checkout.CheckoutAsync(unknown, customer.Id, TestAddress.Home),
            () => _orders.GetOrderAsync(unknown, customer.Id),
            () => _orders.GetCustomerOrdersAsync(unknown)
        ];

        foreach (var call in calls) await call.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task Checkout_Should_RejectAnotherCustomersBasket()
    {
        var (product, customer) = await SeedAsync();
        var basket = await CreateBasketAsync(customer);
        await _baskets.AddItemToBasketAsync(basket.Id, customer.Id, product.Id, 1);

        var act = () => _checkout.CheckoutAsync(basket.Id, Guid.NewGuid(), TestAddress.Home);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task ChangingCompletedBasket_Should_LeaveStockUnchanged()
    {
        var (product, customer) = await SeedAsync();
        var basket = await BuyAsync(product, customer, 2);

        var add = () => _baskets.AddItemToBasketAsync(basket.Id, customer.Id, product.Id, 1);
        var remove = () => _baskets.RemoveItemFromBasketAsync(basket.Id, customer.Id, product.Id);

        await add.Should().ThrowAsync<BusinessRuleException>();
        await remove.Should().ThrowAsync<BusinessRuleException>();
        product.Stock.Quantity.Should().Be(8);
    }

    [Fact]
    public async Task RemovingItem_Should_ReturnStock()
    {
        var (product, customer) = await SeedAsync();
        var basket = await CreateBasketAsync(customer);
        await _baskets.AddItemToBasketAsync(basket.Id, customer.Id, product.Id, 4);
        product.Stock.Quantity.Should().Be(6);

        await _baskets.RemoveItemFromBasketAsync(basket.Id, customer.Id, product.Id);

        product.Stock.Quantity.Should().Be(10);
        basket.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task AddingMoreThanStock_Should_FailAndLeaveStockUnchanged()
    {
        var (product, customer) = await SeedAsync();
        var basket = await CreateBasketAsync(customer);

        var act = () => _baskets.AddItemToBasketAsync(basket.Id, customer.Id, product.Id, 11);

        await act.Should().ThrowAsync<BusinessRuleException>();
        product.Stock.Quantity.Should().Be(10);
    }

    private async Task<(Product, Customer)> SeedAsync()
    {
        await _products.CreateProductAsync("picture", "Product", "Description", 100m, 10);
        _db.Customers.Add(new Customer("Test"));
        await _db.SaveChangesAsync();
        return (await _db.Products.SingleAsync(), await _db.Customers.SingleAsync());
    }

    private async Task<Basket> CreateBasketAsync(Customer customer)
    {
        await _baskets.CreateBasketAsync(customer.Id);
        return await _db.Baskets.SingleAsync(b => b.Status == BasketStatus.Active);
    }

    private async Task<Basket> BuyAsync(Product product, Customer customer, int quantity)
    {
        var basket = await CreateBasketAsync(customer);
        await _baskets.AddItemToBasketAsync(basket.Id, customer.Id, product.Id, quantity);
        await _checkout.CheckoutAsync(basket.Id, customer.Id, TestAddress.Home);
        return basket;
    }
}
