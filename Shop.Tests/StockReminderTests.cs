using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Shop.Application.Services;
using Shop.Domain.Entities;
using Shop.Domain.Exceptions;
using Shop.Domain.ValueObjects;
using Shop.Infrastructure.DataAccess;
using Shop.Infrastructure.Email;
using Shop.Infrastructure.Identity;
using Shop.Infrastructure.Options;
using Shop.Infrastructure.Repositories;

namespace Shop.Tests;

/// <summary>Who can ask for an email about a sold-out product, and what it says. Api/StockReminderTests sends real ones.</summary>
public class StockReminderTests
{
    private readonly ShopDbContext _db = new(new DbContextOptionsBuilder<ShopDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .Options);

    [Fact]
    public async Task Asking_Should_BeRemembered_Once()
    {
        var (sara, omar) = (await AddCustomerAsync("sara@example.com"), await AddCustomerAsync("omar@example.com"));
        var lamp = await AddProductAsync();

        await Reminders().AskAsync(lamp.Id, sara);
        await Reminders().AskAsync(lamp.Id, sara);

        (await _db.StockReminders.CountAsync()).Should().Be(1);
        (await Reminders().GetProductIdsAsync(sara)).Should().Equal(lamp.Id);
        (await Reminders().GetProductIdsAsync(omar)).Should().BeEmpty();
    }

    [Fact]
    public async Task Asking_Should_BeRefused_When_ItCouldNotHelp()
    {
        var (sara, unconfirmed) = (await AddCustomerAsync("sara@example.com"), await AddCustomerAsync("typo@example.com", isConfirmed: false));
        var (lamp, inStock, offSale) = (await AddProductAsync(), await AddProductAsync(stock: 1), await AddProductAsync(isOnSale: false));

        await Expect<NotFoundException>(Guid.NewGuid(), sara, "Product not found.");
        await Expect<BusinessRuleException>(inStock.Id, sara, "Lamp is in stock.");
        await Expect<BusinessRuleException>(offSale.Id, sara, "Lamp is no longer on sale.");
        await Expect<BusinessRuleException>(lamp.Id, unconfirmed, "Please confirm your email first. Then we can write to you.");
        (await _db.StockReminders.AnyAsync()).Should().BeFalse();

        async Task Expect<TException>(Guid product, Guid customer, string message) where TException : Exception
        {
            var ask = () => Reminders().AskAsync(product, customer);
            await ask.Should().ThrowAsync<TException>().WithMessage(message);
        }
    }

    [Fact]
    public async Task EveryoneWaiting_Should_GetOneEmail()
    {
        var lamp = await AddProductAsync();
        var mug = await AddProductAsync("Mug");
        foreach (var email in new[] { "sara@example.com", "omar@example.com" })
        {
            var customer = await AddCustomerAsync(email);
            await Reminders().AskAsync(lamp.Id, customer);
            await Reminders().AskAsync(mug.Id, customer);
        }
        await RestockAsync(lamp, 1);

        await SendAsync(lamp);
        await SendAsync(lamp);

        var emails = await _db.Emails.ToListAsync();
        emails.Select(e => e.To).Should().BeEquivalentTo("sara@example.com", "omar@example.com");
        emails[0].Subject.Should().Be("A product you wanted is back");
        emails[0].Body.ReplaceLineEndings("\n").Should().Be(
            """
            Hello,

            Lamp is back in stock. We can't keep one for you, so it may sell out again.

            You can find it here:
            http://localhost:3000

            We only write once. If you miss it, you can ask for another email there.
            """.ReplaceLineEndings("\n"));
        (await _db.StockReminders.Select(r => r.ProductId).Distinct().ToListAsync()).Should().Equal(mug.Id);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task AProductThatIsGoneAgain_Should_KeepEveryoneWaiting(int stock, bool isOnSale)
    {
        var lamp = await AddProductAsync();
        await Reminders().AskAsync(lamp.Id, await AddCustomerAsync("sara@example.com"));
        if (stock > 0) await RestockAsync(lamp, stock);
        lamp.PutOnSale(isOnSale);
        await _db.SaveChangesAsync();

        await SendAsync(lamp);

        (await _db.Emails.AnyAsync()).Should().BeFalse();
        (await _db.StockReminders.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task AnUnconfirmedAddress_Should_GetNothing()
    {
        var lamp = await AddProductAsync(stock: 1);
        _db.StockReminders.Add(new StockReminder(lamp.Id, await AddCustomerAsync("typo@example.com", isConfirmed: false)));
        await _db.SaveChangesAsync();

        await SendAsync(lamp);

        (await _db.Emails.AnyAsync()).Should().BeFalse();
    }

    private StockReminderService Reminders()
    {
        _db.ChangeTracker.Clear(); // like a new request
        return new StockReminderService(new StockReminderRepository(_db), new ProductRepository(_db), new CustomerRepository(_db));
    }

    private async Task SendAsync(Product product)
    {
        _db.ChangeTracker.Clear();
        await new StockReminderEmails(_db, Options.Create(new EmailOptions { ShopUrl = "http://localhost:3000/" })).SendAsync(product.Id);
    }

    private async Task RestockAsync(Product product, int quantity)
    {
        _db.ChangeTracker.Clear();
        _db.Products.Attach(product);
        product.ChangeStock(quantity);
        await _db.SaveChangesAsync();
    }

    private async Task<Guid> AddCustomerAsync(string email, bool isConfirmed = true)
    {
        var customer = new Customer("Test");
        _db.Users.Add(new Account { Email = email, EmailConfirmed = isConfirmed, Customer = customer });
        await _db.SaveChangesAsync();
        return customer.Id;
    }

    private async Task<Product> AddProductAsync(string title = "Lamp", int stock = 0, bool isOnSale = true)
    {
        var product = new Product("picture", title, "Description", new Price(10m), new Stock(stock));
        product.PutOnSale(isOnSale);
        _db.Products.Add(product);
        await _db.SaveChangesAsync();
        return product;
    }
}
