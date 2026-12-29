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
        var order = new Order(Guid.NewGuid(), [], new Price(0), TestAddress.Home);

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

             We will send it to:
             Sara Miller
             12 Lake Road
             K1A 0B1 Ottawa
             Canada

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
    public async Task ThePaidOrder_Should_SaySo()
    {
        var order = await BuyAsync(isConfirmed: true, paid: 95m, ("Lamp", 100m, 1));
        await AddPaymentAsync(order, 95m);

        await SendAsync(order);

        (await _db.Emails.SingleAsync()).Body.ReplaceLineEndings("\n").Should().Contain("Total: $95.00\nPaid: $95.00\n\nWe will send it to:");
    }

    [Fact]
    public async Task AnOlderOrder_Should_GetAnEmail_WithoutAnAddress()
    {
        var order = await BuyAsync(isConfirmed: true, paid: 25m, ("Lamp", 25m, 1));
        _db.Orders.Attach(order);
        _db.Entry(order).Reference(o => o.Address).CurrentValue = null; // from before the shop asked for it
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        await SendAsync(order);

        (await _db.Emails.SingleAsync()).Body.ReplaceLineEndings("\n").Should()
            .Contain("Total: $25.00\n\nAll your orders").And.NotContain("send it to");
    }

    [Fact]
    public async Task AShippedOrder_Should_GetAnEmail_WithTheItemsAndTheAddress()
    {
        var order = await BuyAsync(isConfirmed: true, paid: 50m, ("Lamp", 25m, 2));

        await Emails().SendShippedAsync(order.Id);

        var email = await _db.Emails.SingleAsync();
        var number = order.Id.ToString()[..8];
        email.To.Should().Be("sara@example.com");
        email.Subject.Should().Be($"Your order {number} is on its way");
        email.Body.ReplaceLineEndings("\n").Should().Be(
            $"""
             Hello,

             your order {number} is on its way:

             2 × Lamp

             We sent it to:
             Sara Miller
             12 Lake Road
             K1A 0B1 Ottawa
             Canada

             All your orders are here:
             http://localhost:3000/orders
             """.ReplaceLineEndings("\n"));
    }

    [Theory]
    [InlineData(false, "\n\nThe 5% off your next purchase came with this order, so it is cancelled too.")]
    [InlineData(true, "")]
    public async Task ACancelledOrder_Should_GetAnEmail_ThatSaysWhatHappensToTheDiscount(bool usedDiscount, string note)
    {
        var order = await BuyAsync(isConfirmed: true, paid: 50m, usedDiscount, ("Lamp", 25m, 2));

        await Emails().SendCancelledAsync(order.Id);

        var email = await _db.Emails.SingleAsync();
        var number = order.Id.ToString()[..8];
        email.To.Should().Be("sara@example.com");
        email.Subject.Should().Be($"Your order {number} is cancelled");
        email.Body.ReplaceLineEndings("\n").Should().Be(
            $"""
             Hello,

             your order {number} is cancelled. We will not send:

             2 × Lamp{note}

             All your orders are here:
             http://localhost:3000/orders
             """.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task ACancelledOrderThatWasPaid_Should_SayThatTheMoneyGoesBack()
    {
        var order = await BuyAsync(isConfirmed: true, paid: 95m, ("Lamp", 100m, 1));
        await AddPaymentAsync(order, 95m);

        await Emails().SendCancelledAsync(order.Id);

        (await _db.Emails.SingleAsync()).Body.ReplaceLineEndings("\n").Should()
            .Contain("1 × Lamp\n\nYou paid $95.00, and all of it is on its way back.\n\nThe 5% off");
    }

    [Fact]
    public async Task AnUnconfirmedAddress_Should_GetNothing()
    {
        // It may be a typo, and would show the purchase to a stranger.
        var order = await BuyAsync(isConfirmed: false, paid: 25m, ("Lamp", 25m, 1));
        await SendAsync(order);
        await Emails().SendShippedAsync(order.Id);
        await Emails().SendCancelledAsync(order.Id);

        (await _db.Emails.AnyAsync()).Should().BeFalse();
    }

    private async Task AddPaymentAsync(Order order, decimal amount)
    {
        var payment = new Payment(order.CustomerId, Guid.NewGuid(), new Price(amount), TestAddress.Home, DateTimeOffset.UtcNow);
        payment.Complete();
        _db.Add(payment);
        _db.Orders.Attach(order);
        _db.Entry(order).Reference(o => o.Payment).CurrentValue = payment;
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
    }

    private Task SendAsync(Order order) => Emails().SendConfirmationAsync(order.Id);

    private OrderEmails Emails() => new(_db, Options.Create(new EmailOptions { ShopUrl = "http://localhost:3000/" }));

    private Task<Order> BuyAsync(bool isConfirmed, decimal paid, params (string Title, decimal Price, int Quantity)[] items) =>
        BuyAsync(isConfirmed, paid, usedDiscount: false, items);

    private async Task<Order> BuyAsync(bool isConfirmed, decimal paid, bool usedDiscount,
        params (string Title, decimal Price, int Quantity)[] items)
    {
        var customer = new Customer("Sara");
        _db.Users.Add(new Account { Email = "sara@example.com", EmailConfirmed = isConfirmed, Customer = customer });
        await _db.SaveChangesAsync();

        var basket = new Basket(customer.Id);
        foreach (var (title, price, quantity) in items)
        {
            basket.AddItem(new Product(Guid.NewGuid(), "picture", title, "Description", new Price(price), new Stock(10)), quantity).Reserve();
        }

        var order = new Order(customer.Id, basket.Items, new Price(paid), TestAddress.Home, usedDiscount);
        _db.Orders.Add(order);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        return order;
    }
}
