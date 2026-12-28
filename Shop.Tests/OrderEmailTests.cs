using System.Globalization;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Shop.Domain.Entities;
using Shop.Domain.Events.Order;
using Shop.Domain.ValueObjects;
using Shop.Infrastructure.DataAccess;
using Shop.Infrastructure.Email;
using Shop.Infrastructure.Identity;
using Shop.Infrastructure.Options;

namespace Shop.Tests;

/// <summary>What the email about a purchase says, and who gets one. Api/OrderEmailTests buys something for real.</summary>
public class OrderEmailTests
{
    private readonly ShopDbContext _db = new(new DbContextOptionsBuilder<ShopDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .Options);

    [Fact]
    public void AnOrder_Should_RaiseAnEvent_WithItsId()
    {
        var order = new Order(Guid.NewGuid(), [], new Price(0));

        order.Id.Should().NotBeEmpty();
        order.DomainEvents.Should().ContainSingle().Which.Should().BeOfType<OrderCreatedEvent>()
            .Which.OrderId.Should().Be(order.Id);
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    public async Task TheEmail_Should_ShowWhatWasBoughtAndPaid_InAnyLanguageOfTheServer(string language)
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(language); // only for this test
        var order = await BuyAsync(isConfirmed: true, paid: 2370.25m, ("Desk", 1247.50m, 2));

        await SendAsync(order);

        var email = await _db.Emails.SingleAsync();
        var number = order.Id.ToString()[..8];
        email.To.Should().Be("sara@example.com");
        email.Subject.Should().Be($"Your order {number} at Shop");
        email.Body.ReplaceLineEndings("\n").Should().Be(
            $"""
             Hello,

             thank you for your purchase. This is your order {number}:

             2 × Desk: $2,495.00
             Discount: -$124.75
             Total: $2,370.25

             All your orders are here:
             http://localhost:3000/orders
             """.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task TheEmail_Should_ShowEveryItem_AndNoDiscount_When_ThereWasNone()
    {
        await SendAsync(await BuyAsync(isConfirmed: true, paid: 74.90m, ("Lamp", 24.95m, 2), ("Mug", 25m, 1)));

        (await _db.Emails.SingleAsync()).Body.Should()
            .Contain("2 × Lamp: $49.90").And.Contain("1 × Mug: $25.00").And.Contain("Total: $74.90").And.NotContain("Discount");
    }

    [Fact]
    public async Task AnUnconfirmedAddress_Should_GetNothing()
    {
        // It may be a typo, and would show the purchase to a stranger.
        await SendAsync(await BuyAsync(isConfirmed: false, paid: 25m, ("Lamp", 25m, 1)));

        (await _db.Emails.AnyAsync()).Should().BeFalse();
    }

    private Task SendAsync(Order order) =>
        new OrderEmails(_db, Options.Create(new EmailOptions { ShopUrl = "http://localhost:3000/" })).SendConfirmationAsync(order.Id);

    private async Task<Order> BuyAsync(bool isConfirmed, decimal paid, params (string Title, decimal Price, int Quantity)[] items)
    {
        var customer = new Customer("Sara");
        _db.Users.Add(new Account { Email = "sara@example.com", EmailConfirmed = isConfirmed, Customer = customer });
        await _db.SaveChangesAsync();

        var basket = new Basket(customer.Id);
        foreach (var (title, price, quantity) in items)
        {
            basket.AddItem(new Product(Guid.NewGuid(), "picture", title, "Description", new Price(price), new Stock(10)), quantity).Reserve();
        }

        var order = new Order(customer.Id, basket.Items, new Price(paid));
        _db.Orders.Add(order);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        return order;
    }
}
