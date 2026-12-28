using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Shop.Application.Services;
using Shop.Domain.Entities;
using Shop.Domain.Enums;
using Shop.Domain.Events.Basket;
using Shop.Domain.Exceptions;
using Shop.Infrastructure.DataAccess;
using Shop.Infrastructure.Repositories;

namespace Shop.Tests;

/// <summary>What happens to stock when a basket is abandoned, and when its customer comes back.</summary>
public class BasketReservationTests
{
    private readonly ShopDbContext _db;
    private readonly BasketRepository _basketRepository;
    private readonly ProductService _products;
    private readonly BasketService _baskets;
    private readonly CheckoutService _checkout;
    private readonly Guid _customer;

    private static DateTimeOffset Later => DateTimeOffset.UtcNow.AddMinutes(1);

    public BasketReservationTests()
    {
        _db = new ShopDbContext(new DbContextOptionsBuilder<ShopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);
        var customers = new CustomerRepository(_db);
        var discounts = new DiscountRepository(_db);
        _basketRepository = new BasketRepository(_db);
        _products = new ProductService(new ProductRepository(_db));
        _baskets = new BasketService(_basketRepository, _products, discounts, new DiscountService(discounts), customers);
        _checkout = new CheckoutService(_baskets, new OrderService(new OrderRepository(_db), customers, new ProductRepository(_db), new DiscountRepository(_db)));

        var customer = new Customer("Test");
        _db.Add(customer);
        _db.SaveChanges();
        _customer = customer.Id;
    }

    [Fact]
    public async Task Release_Should_ReturnStockAndKeepItems()
    {
        var product = await CreateProductAsync("Lamp", 10);
        var basket = await CreateBasketAsync((product, 4));
        (await StockAsync(product)).Should().Be(6);
        var saves = 0;
        _db.SavedChanges += (_, _) => saves++;

        await _baskets.ReleaseInactiveBasketAsync(basket, Later);

        saves.Should().Be(1);
        (await StockAsync(product)).Should().Be(10);
        var item = (await LoadAsync(basket)).Items.Should().ContainSingle().Subject;
        item.Quantity.Should().Be(4);
        item.IsReserved.Should().BeFalse();
        (await _db.OutboxMessages.ToListAsync()).Select(m => m.ReadEvent()).OfType<BasketItemsReleasedEvent>()
            .Should().ContainSingle().Which.Basket.Id.Should().Be(basket);
    }

    [Fact]
    public async Task Release_Should_ReturnStockOnlyOnce()
    {
        var product = await CreateProductAsync("Lamp", 10);
        var basket = await CreateBasketAsync((product, 4));

        await _baskets.ReleaseInactiveBasketAsync(basket, Later);
        await _baskets.ReleaseInactiveBasketAsync(basket, Later);

        (await StockAsync(product)).Should().Be(10);
    }

    [Fact]
    public async Task Release_Should_SkipBasketsThatChangedMeanwhile()
    {
        var product = await CreateProductAsync("Lamp", 10);
        var basket = await CreateBasketAsync();
        var before = DateTimeOffset.UtcNow;
        await _baskets.AddItemToBasketAsync(basket, _customer, product, 4);

        await _baskets.ReleaseInactiveBasketAsync(basket, before);

        (await StockAsync(product)).Should().Be(6);
    }

    [Fact]
    public async Task Release_Should_SkipCompletedBaskets()
    {
        var product = await CreateProductAsync("Lamp", 10);
        var basket = await CreateBasketAsync((product, 4));
        await _checkout.CheckoutAsync(basket, _customer, TestAddress.Home);

        await _baskets.ReleaseInactiveBasketAsync(basket, Later);

        (await StockAsync(product)).Should().Be(6);
    }

    [Fact]
    public async Task RemovedItem_Should_LeaveNoRowBehind()
    {
        var lamp = await CreateProductAsync("Lamp", 10);
        var mug = await CreateProductAsync("Mug", 10);
        var basket = await CreateBasketAsync((lamp, 1), (mug, 1));

        await _baskets.RemoveItemFromBasketAsync(basket, _customer, lamp);

        _db.ChangeTracker.Clear();
        (await _db.Set<BasketItem>().Include(i => i.Product).ToListAsync())
            .Should().ContainSingle().Which.Product.Id.Should().Be(mug);
    }

    [Fact]
    public async Task Changes_Should_RestartTheClock()
    {
        var product = await CreateProductAsync("Lamp", 10);
        var basket = await CreateBasketAsync();
        var created = (await LoadAsync(basket)).LastChangedAt;
        created.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));

        await _baskets.AddItemToBasketAsync(basket, _customer, product, 1);
        var added = (await LoadAsync(basket)).LastChangedAt;
        await _baskets.AddItemToBasketAsync(basket, _customer, product, 1);
        var addedAgain = (await LoadAsync(basket)).LastChangedAt;
        await _baskets.RemoveItemFromBasketAsync(basket, _customer, product);
        var removed = (await LoadAsync(basket)).LastChangedAt;

        new[] { created, added, addedAgain, removed }.Should().BeInAscendingOrder().And.OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task Search_Should_FindOnlyInactiveBasketsWithReservedItems()
    {
        var product = await CreateProductAsync("Lamp", 10);
        await CreateBasketAsync();
        var released = await CreateBasketAsync((product, 1));
        await _baskets.ReleaseInactiveBasketAsync(released, Later);
        await _checkout.CheckoutAsync(await CreateBasketAsync((product, 1)), _customer, TestAddress.Home);
        var abandoned = await CreateBasketAsync((product, 1));

        (await _basketRepository.GetInactiveIdsAsync(Later)).Should().Equal(abandoned);
        (await _basketRepository.GetInactiveIdsAsync(DateTimeOffset.UtcNow.AddMinutes(-1))).Should().BeEmpty();
    }

    [Fact]
    public async Task Checkout_Should_ReserveReleasedItemsAgain()
    {
        var product = await CreateProductAsync("Lamp", 10);
        var basket = await CreateReleasedBasketAsync((product, 4));
        var saves = 0;
        _db.SavedChanges += (_, _) => saves++;

        await _checkout.CheckoutAsync(basket, _customer, TestAddress.Home);

        saves.Should().Be(1);
        (await StockAsync(product)).Should().Be(6);
        (await LoadAsync(basket)).Status.Should().Be(BasketStatus.Completed);
    }

    [Fact]
    public async Task Checkout_Should_NameEveryShortItem_And_BuyNothing()
    {
        var lamp = await CreateProductAsync("Lamp", 2);
        var mug = await CreateProductAsync("Mug", 1);
        var plate = await CreateProductAsync("Plate", 5);
        var basket = await CreateReleasedBasketAsync((lamp, 2), (mug, 1), (plate, 1));
        await CreateBasketAsync((lamp, 1), (mug, 1));

        var act = () => _checkout.CheckoutAsync(basket, _customer, TestAddress.Home);

        (await act.Should().ThrowAsync<BusinessRuleException>()).Which.Message.Should()
            .Contain("Lamp (1 left)").And.Contain("Mug (sold out)").And.NotContain("Plate");
        (await StockAsync(plate)).Should().Be(5);
        (await _db.Orders.AnyAsync()).Should().BeFalse();
        var kept = await LoadAsync(basket);
        kept.Status.Should().Be(BasketStatus.Active);
        kept.Items.Should().HaveCount(3);
    }

    [Fact]
    public async Task RemovingReleasedItem_Should_NotReturnStockAgain()
    {
        var product = await CreateProductAsync("Lamp", 10);
        var basket = await CreateReleasedBasketAsync((product, 4));

        await _baskets.RemoveItemFromBasketAsync(basket, _customer, product);

        (await StockAsync(product)).Should().Be(10);
        (await LoadAsync(basket)).Items.Should().BeEmpty();
    }

    [Fact]
    public async Task AddingMore_Should_ReserveOnlyThatItemAgain()
    {
        var lamp = await CreateProductAsync("Lamp", 10);
        var mug = await CreateProductAsync("Mug", 10);
        var basket = await CreateReleasedBasketAsync((lamp, 2), (mug, 3));

        await _baskets.AddItemToBasketAsync(basket, _customer, lamp, 1);

        (await StockAsync(lamp)).Should().Be(7);
        (await StockAsync(mug)).Should().Be(10);
        var items = (await LoadAsync(basket)).Items;
        items.Single(i => i.Product.Id == lamp).IsReserved.Should().BeTrue();
        items.Single(i => i.Product.Id == mug).IsReserved.Should().BeFalse();
    }

    [Theory]
    [InlineData(9)] // 9 are in stock, but not the 2 already in the basket as well
    [InlineData(0)]
    [InlineData(-1)]
    public async Task AddingAnImpossibleQuantity_Should_LeaveAReleasedItemAlone(int quantity)
    {
        var product = await CreateProductAsync("Lamp", 10);
        var basket = await CreateReleasedBasketAsync((product, 2));

        var act = () => _baskets.AddItemToBasketAsync(basket, _customer, product, quantity);

        await act.Should().ThrowAsync<BusinessRuleException>();
        (await StockAsync(product)).Should().Be(10);
        (await LoadAsync(basket)).Items.Single().Quantity.Should().Be(2);
    }

    [Fact]
    public async Task AddingToAShortItem_Should_ExplainWhy()
    {
        // The products page shows "2 in stock", so a plain "insufficient stock" would look wrong.
        var product = await CreateProductAsync("Lamp", 2);
        var basket = await CreateReleasedBasketAsync((product, 2));

        var act = () => _baskets.AddItemToBasketAsync(basket, _customer, product, 1);

        (await act.Should().ThrowAsync<BusinessRuleException>()).Which.Message.Should()
            .Be("Insufficient stock for product Lamp: 2 left, and the basket already has 2.");
    }

    private Task<Guid> CreateProductAsync(string title, int stock) =>
        _products.CreateProductAsync("picture", title, "Description", 100m, stock);

    private async Task<Guid> CreateBasketAsync(params (Guid Product, int Quantity)[] items)
    {
        var basket = await _baskets.CreateBasketAsync(_customer);
        foreach (var (product, quantity) in items) await _baskets.AddItemToBasketAsync(basket, _customer, product, quantity);
        return basket;
    }

    private async Task<Guid> CreateReleasedBasketAsync(params (Guid Product, int Quantity)[] items)
    {
        var basket = await CreateBasketAsync(items);
        await _baskets.ReleaseInactiveBasketAsync(basket, Later);
        return basket;
    }

    // Both read what was saved, not what a failed change left in memory.
    private async Task<Basket> LoadAsync(Guid basket)
    {
        _db.ChangeTracker.Clear();
        return await Task.FromResult(_basketRepository.GetById(basket)!);
    }

    private Task<int> StockAsync(Guid product)
    {
        _db.ChangeTracker.Clear();
        return _db.Products.Where(p => p.Id == product).Select(p => p.Stock.Quantity).SingleAsync();
    }
}
