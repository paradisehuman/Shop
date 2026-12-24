using System.Text.Json;
using AwesomeAssertions;
using Shop.Domain.Entities;
using Shop.Domain.Enums;
using Shop.Domain.Events.Basket;
using Shop.Domain.ValueObjects;

namespace Shop.Tests;

public class DomainTests
{
    private static Product CreateProduct(decimal price = 50m) =>
        new(Guid.NewGuid(), "picture", "Product", "Description", new Price(price), new Stock(10));

    [Fact]
    public void Price_Should_RejectNegativeValues()
    {
        var act = () => new Price(-1m);

        act.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void Stock_Should_RejectNonPositiveChanges(int quantity)
    {
        var stock = new Stock(10);

        stock.Invoking(s => s.IncreaseStock(quantity)).Should().Throw<ArgumentException>();
        stock.Invoking(s => s.ReduceStock(quantity)).Should().Throw<ArgumentException>();
        stock.Quantity.Should().Be(10);
    }

    [Fact]
    public void Basket_Should_MergeQuantities_When_SameProductIsAddedTwice()
    {
        var product = CreateProduct();
        var basket = new Basket(Guid.NewGuid());

        basket.AddItem(product, 1);
        basket.AddItem(product, 2);

        basket.Items.Should().ContainSingle().Which.Quantity.Should().Be(3);
        basket.TotalPrice.Value.Should().Be(150m);
    }

    [Fact]
    public void Basket_Should_SubtractDiscountFromTotal()
    {
        var basket = new Basket(Guid.NewGuid());
        basket.AddItem(CreateProduct(100m), 2);

        basket.ApplyDiscount(new Discount(0.05m, "5% off", basket.CustomerId));

        basket.TotalDiscountPrice.Value.Should().Be(10m);
        basket.TotalPrice.Value.Should().Be(190m);
    }

    [Fact]
    public void CompletedBasket_Should_RejectFurtherChanges()
    {
        var product = CreateProduct();
        var basket = new Basket(Guid.NewGuid());
        basket.AddItem(product, 1);
        basket.CompletePurchase();

        basket.Status.Should().Be(BasketStatus.Completed);
        basket.Invoking(b => b.AddItem(product, 1)).Should().Throw<InvalidOperationException>();
        basket.Invoking(b => b.RemoveItem(product.Id)).Should().Throw<InvalidOperationException>();
        basket.Invoking(b => b.CompletePurchase()).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Basket_Should_RaiseEventsInOrder()
    {
        var basket = new Basket(Guid.NewGuid());
        basket.AddItem(CreateProduct(), 1);
        basket.CompletePurchase();

        basket.DomainEvents.Select(e => e.GetType()).Should().Equal(
            typeof(BasketCreatedEvent), typeof(BasketItemAddedEvent), typeof(BasketCompletedEvent));
    }

    [Fact]
    public void BasketEvents_Should_KeepBasketId_When_SentAsJson()
    {
        var basket = new Basket(Guid.NewGuid());
        basket.Id.Should().NotBeEmpty();

        var created = JsonSerializer.Deserialize<BasketCreatedEvent>(
            JsonSerializer.Serialize(new BasketCreatedEvent(basket)));
        var completed = JsonSerializer.Deserialize<BasketCompletedEvent>(
            JsonSerializer.Serialize(new BasketCompletedEvent(basket)));

        created!.BasketId.Should().Be(basket.Id);
        completed!.Basket.Id.Should().Be(basket.Id);
    }

    [Fact]
    public void Discount_Should_BeUsableOnlyOnce()
    {
        var discount = new Discount(0.05m, "5% off", Guid.NewGuid());
        discount.MarkAsUsed();

        discount.Invoking(d => d.MarkAsUsed()).Should().Throw<InvalidOperationException>();
    }
}
