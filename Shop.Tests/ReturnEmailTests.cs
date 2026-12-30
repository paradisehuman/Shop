using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Shop.Domain.Entities;
using Shop.Domain.ValueObjects;
using Shop.Infrastructure.DataAccess;
using Shop.Infrastructure.Email;
using Shop.Infrastructure.Identity;
using Shop.Infrastructure.Options;

namespace Shop.Tests;

/// <summary>What the emails about a return say, and who gets one. Api/ReturnTests sends some for real.</summary>
public class ReturnEmailTests
{
    private const string DiscountIsGone = "The 5% off your next purchase came with this order, so it is cancelled too.";
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    private readonly ShopDbContext _db = new(new DbContextOptionsBuilder<ShopDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .Options);

    [Fact]
    public async Task ARegisteredReturn_Should_SayWhereToSendIt_AndWhatItGives()
    {
        var order = await AddOrderAsync(o => Register(o, 1));

        await Emails().SendRegisteredAsync(order.Returns[0].Id);

        var email = await _db.Emails.SingleAsync();
        var number = order.Id.ToString()[..8];
        email.To.Should().Be("sara@example.com");
        email.Subject.Should().Be($"Your return for order {number}");
        email.Body.ReplaceLineEndings("\n").Should().Be(
            $"""
             Hello,

             we expect these items from your order {number}:

             1 × Mug

             Please send them to:
             Shop Returns, 1 Example Street, 12345 Example City

             You get $19.00 back when they arrive.

             All your orders are here:
             http://localhost:3000/orders
             """.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task AnArrivedReturn_Should_SayThatTheMoneyGoesBack()
    {
        var order = await AddOrderAsync(o => Receive(o, Register(o, 1)));

        await Emails().SendArrivedAsync(order.Returns[0].Id);

        var email = await _db.Emails.SingleAsync();
        var number = order.Id.ToString()[..8];
        email.To.Should().Be("sara@example.com");
        email.Subject.Should().Be($"Your return for order {number} has arrived");
        email.Body.ReplaceLineEndings("\n").Should().Be(
            $"""
             Hello,

             your return for order {number} has arrived:

             1 × Mug

             $19.00 is on its way back.

             All your orders are here:
             http://localhost:3000/orders
             """.ReplaceLineEndings("\n"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheLastReturn_Should_SayThatTheDiscountIsGone(bool usedDiscount)
    {
        var order = await AddOrderAsync(o =>
        {
            Receive(o, Register(o, 1));
            Receive(o, Register(o, 1), Now.AddMinutes(1));
        }, usedDiscount: usedDiscount);

        // Both have arrived before the first email is written. Only one of the two may say it.
        foreach (var parcel in order.Returns) await Emails().SendArrivedAsync(parcel.Id);

        var bodies = (await _db.Emails.ToListAsync()).Select(e => e.Body.ReplaceLineEndings("\n")).ToList();
        bodies.Should().HaveCount(2);
        bodies[0].Should().NotContain("5% off");
        if (usedDiscount) bodies[1].Should().NotContain("5% off");
        else bodies[1].Should().Contain($"$19.00 is on its way back.\n\n{DiscountIsGone}\n\nAll your orders");
    }

    [Theory]
    [InlineData(20, false)] // without a payment
    [InlineData(0, true)] // a free item
    public async Task WithoutMoney_Should_SayNothingAboutIt(decimal price, bool hasPayment)
    {
        var order = await AddOrderAsync(o => Register(o, 1), price, hasPayment);
        await Emails().SendRegisteredAsync(order.Returns[0].Id);
        var saved = await _db.Orders.Include(o => o.Items).Include(o => o.Payment).Include(o => o.Returns).ThenInclude(r => r.Items).SingleAsync();
        Receive(saved, saved.Returns[0]);
        await _db.SaveChangesAsync();

        await Emails().SendArrivedAsync(order.Returns[0].Id);

        (await _db.Emails.ToListAsync()).Should().HaveCount(2).And.OnlyContain(e => !e.Body.Contains('$') && e.Body.Contains("1 × Mug"));
    }

    [Theory]
    [InlineData("withdrawn")]
    [InlineData("closed")]
    [InlineData("arrived")]
    public async Task AReturnThatIsNoLongerExpected_Should_GetNoFirstEmail(string end)
    {
        // The event can arrive late, and nobody should send a parcel then.
        var order = await AddOrderAsync(o =>
        {
            var parcel = Register(o, 1);
            if (end == "withdrawn") o.WithdrawReturn(parcel.Id);
            else if (end == "closed") o.CloseReturn(parcel.Id, Now);
            else Receive(o, parcel);
        });

        await Emails().SendRegisteredAsync(order.Returns[0].Id);

        (await _db.Emails.AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task AnUnconfirmedAddress_Should_GetNothing()
    {
        var order = await AddOrderAsync(o =>
        {
            Register(o, 1);
            Receive(o, Register(o, 1));
        }, isConfirmed: false);

        await Emails().SendRegisteredAsync(order.Returns[0].Id);
        await Emails().SendArrivedAsync(order.Returns[1].Id);

        (await _db.Emails.AnyAsync()).Should().BeFalse();
    }

    private ReturnEmails Emails() => new(_db, Options.Create(new EmailOptions { ShopUrl = "http://localhost:3000/" }),
        Options.Create(new ReturnOptions { Address = "Shop Returns, 1 Example Street, 12345 Example City" }));

    private static OrderReturn Register(Order order, int quantity) => order.RegisterReturn([(order.Items[0].ProductId, quantity)], Now);

    private static void Receive(Order order, OrderReturn parcel, DateTimeOffset? now = null) =>
        order.ReceiveReturn(parcel.Id, new Dictionary<Guid, int>(), now ?? Now);

    /// <summary>Two mugs with 5% off, shipped to Sara.</summary>
    private async Task<Order> AddOrderAsync(Action<Order> prepare, decimal price = 20m, bool hasPayment = true, bool usedDiscount = false,
        bool isConfirmed = true)
    {
        var customer = new Customer("Sara");
        _db.Users.Add(new Account { Email = "sara@example.com", EmailConfirmed = isConfirmed, Customer = customer });
        await _db.SaveChangesAsync();

        var basket = new Basket(customer.Id);
        basket.AddItem(new Product(Guid.NewGuid(), "picture", "Mug", "Description", new Price(price), new Stock(5)), 2).Reserve();
        var paid = price * 2 * 0.95m;
        var payment = hasPayment ? new Payment(customer.Id, basket.Id, new Price(paid), TestAddress.Home, Now) : null;
        payment?.Complete();
        var order = new Order(customer.Id, basket.Items, new Price(paid), TestAddress.Home, usedDiscount, payment);
        order.Ship();
        prepare(order);
        _db.Add(order);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        return order;
    }
}
