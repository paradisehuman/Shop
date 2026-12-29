using System.Globalization;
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

/// <summary>What the email about money that goes back says, and who gets one.</summary>
public class PaymentEmailTests
{
    private readonly ShopDbContext _db = new(new DbContextOptionsBuilder<ShopDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .Options);

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    public async Task TheEmail_Should_SayWhatHappened(string language)
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(language); // only for this test

        await SendAsync(await AddPaymentAsync(isConfirmed: true));

        var email = await _db.Emails.SingleAsync();
        email.To.Should().Be("sara@example.com");
        email.Subject.Should().Be("Your money is on its way back");
        email.Body.ReplaceLineEndings("\n").Should().Be(
            """
            Hello,

            you paid $1,095.00, but your order couldn't be created. Nothing was bought, and your $1,095.00 is on its way back.

            You can try again here:
            http://localhost:3000/basket
            """.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task AnUnconfirmedAddress_Should_GetNoEmail()
    {
        await SendAsync(await AddPaymentAsync(isConfirmed: false));

        (await _db.Emails.AnyAsync()).Should().BeFalse();
    }

    private Task SendAsync(Payment payment) =>
        new PaymentEmails(_db, Options.Create(new EmailOptions { ShopUrl = "http://localhost:3000/" })).SendRefusedAsync(payment.Id);

    private async Task<Payment> AddPaymentAsync(bool isConfirmed)
    {
        var customer = new Customer("Sara");
        _db.Users.Add(new Account { Email = "sara@example.com", EmailConfirmed = isConfirmed, Customer = customer });
        await _db.SaveChangesAsync();
        var payment = new Payment(customer.Id, Guid.NewGuid(), new Price(1095m), TestAddress.Home, DateTimeOffset.UtcNow);
        payment.Refuse();
        _db.Add(payment);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        return payment;
    }
}
