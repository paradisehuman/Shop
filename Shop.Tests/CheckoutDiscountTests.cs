using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using Shop.Application.Services;
using Shop.Domain.Entities;
using Shop.Domain.Enums;
using Shop.Infrastructure.Contracts;
using Shop.Infrastructure.DataAccess;
using Shop.Infrastructure.Repositories;

namespace Shop.Tests;

/// <summary>Runs the real services and repositories against EF Core's in-memory provider.</summary>
public class CheckoutDiscountTests
{
    private readonly ShopDbContext _db;
    private readonly ProductService _products;
    private readonly CustomerService _customers;
    private readonly BasketService _baskets;
    private readonly CheckoutService _checkout;

    public CheckoutDiscountTests()
    {
        var dispatcher = Mock.Of<IDomainEventDispatcher>();
        _db = new ShopDbContext(new DbContextOptionsBuilder<ShopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

        var discountRepository = new DiscountRepository(_db);
        _products = new ProductService(new ProductRepository(_db, dispatcher));
        _customers = new CustomerService(new CustomerRepository(_db, dispatcher));
        _baskets = new BasketService(new BasketRepository(_db, dispatcher), _products, discountRepository,
            new DiscountService(discountRepository));
        _checkout = new CheckoutService(_baskets, new OrderService(new OrderRepository(_db)));
    }

    [Fact]
    public async Task SecondPurchase_Should_GetFivePercentDiscount()
    {
        var (product, customer) = await SeedAsync();

        var first = await BuyAsync(product, customer, 1);
        var second = await BuyAsync(product, customer, 2);

        first.TotalPrice.Value.Should().Be(100m);
        second.TotalPrice.Value.Should().Be(190m);
        _baskets.GetAllDiscountPrices().Should().Be(10m);
        (await _db.Discounts.CountAsync(d => d.Status == DiscountStatus.Used)).Should().Be(1);
        (await _db.Discounts.CountAsync(d => d.Status == DiscountStatus.Active)).Should().Be(1);
    }

    [Fact]
    public async Task Checkout_Should_RejectEmptyBasket()
    {
        var (_, customer) = await SeedAsync();
        var basket = await CreateBasketAsync(customer);

        var act = () => _checkout.CheckoutAsync(basket.Id, customer.Id);

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task RemovingItem_Should_ReturnStock()
    {
        var (product, customer) = await SeedAsync();
        var basket = await CreateBasketAsync(customer);
        await _baskets.AddItemToBasketAsync(basket.Id, product.Id, 4);
        product.Stock.Quantity.Should().Be(6);

        await _baskets.RemoveItemFromBasketAsync(basket.Id, product.Id);

        product.Stock.Quantity.Should().Be(10);
        basket.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task AddingMoreThanStock_Should_FailAndLeaveStockUnchanged()
    {
        var (product, customer) = await SeedAsync();
        var basket = await CreateBasketAsync(customer);

        var act = () => _baskets.AddItemToBasketAsync(basket.Id, product.Id, 11);

        await act.Should().ThrowAsync<InvalidOperationException>();
        product.Stock.Quantity.Should().Be(10);
    }

    private async Task<(Product, Customer)> SeedAsync()
    {
        await _products.CreateProductAsync("picture", "Product", "Description", 100m, 10);
        await _customers.CreateCustomerAsync("Test");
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
        await _baskets.AddItemToBasketAsync(basket.Id, product.Id, quantity);
        await _checkout.CheckoutAsync(basket.Id, customer.Id);
        return basket;
    }
}
