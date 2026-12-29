using AwesomeAssertions;
using Shop.Domain.Entities;
using Shop.Domain.Events.Product;
using Shop.Domain.ValueObjects;

namespace Shop.Tests;

/// <summary>When a product counts as back. StockReminderTests has the emails that follow.</summary>
public class ProductAvailableTests
{
    private readonly Basket _basket = new(Guid.NewGuid());

    [Fact]
    public void AddingStock_Should_RaiseTheEvent_WithTheProductsId()
    {
        var product = NewProduct(stock: 0);

        product.ChangeStock(5);

        product.DomainEvents.Should().ContainSingle().Which.Should().BeOfType<ProductAvailableEvent>()
            .Which.ProductId.Should().Be(product.Id);
    }

    [Fact]
    public void PuttingOnSale_Should_RaiseTheEvent_OnlyWithStock()
    {
        var (full, empty) = (NewProduct(stock: 1), NewProduct(stock: 0));

        foreach (var product in new[] { full, empty })
        {
            product.PutOnSale(false);
            product.PutOnSale(true);
        }

        CountEvents(full).Should().Be(1);
        CountEvents(empty).Should().Be(0);
    }

    [Fact]
    public void ReleasingTheLastItems_Should_RaiseTheEvent()
    {
        var product = NewProduct(stock: 2);
        _basket.AddItem(product, 2).Reserve();

        _basket.ReleaseItems();

        product.Stock.Quantity.Should().Be(2);
        CountEvents(product).Should().Be(1);
    }

    [Fact]
    public void TakingFewer_Should_RaiseTheEvent()
    {
        var product = NewProduct(stock: 2);
        _basket.AddItem(product, 2).Reserve();

        _basket.ChangeQuantity(product.Id, 1);

        product.Stock.Quantity.Should().Be(1);
        CountEvents(product).Should().Be(1);
    }

    [Fact]
    public void MoreStock_Should_RaiseNothing_When_ThereWasSomeAlready()
    {
        var product = NewProduct(stock: 1);

        product.ChangeStock(5);
        product.ReturnStock(1);
        product.PutOnSale(true);

        product.Stock.Quantity.Should().Be(7);
        CountEvents(product).Should().Be(0);
    }

    [Fact]
    public void AProductOffSale_Should_WaitUntilItIsOnSaleAgain()
    {
        var product = NewProduct(stock: 0);
        product.PutOnSale(false);

        product.ReturnStock(3);
        CountEvents(product).Should().Be(0);

        product.PutOnSale(true);
        CountEvents(product).Should().Be(1);
    }

    [Fact]
    public void SellingOutAgain_Should_RaiseTheEventNextTime()
    {
        var product = NewProduct(stock: 0);

        product.ChangeStock(1);
        product.ChangeStock(-1);
        product.ChangeStock(1);

        CountEvents(product).Should().Be(2);
    }

    private static int CountEvents(Product product) => product.DomainEvents.OfType<ProductAvailableEvent>().Count();

    private static Product NewProduct(int stock) =>
        new(Guid.NewGuid(), "picture", "Lamp", "Description", new Price(10m), new Stock(stock));
}
