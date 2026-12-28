using System.Net;
using System.Net.Http.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shop.Controllers;
using Shop.Infrastructure.Identity;
using Shop.Infrastructure.Options;

namespace Shop.Tests.Api;

/// <summary>Only an admin manages the shop.</summary>
public class AdminTests(ShopApiFactory factory) : ApiTestBase(factory)
{
    [Fact]
    public async Task AddingProducts_Should_NeedAnAdmin()
    {
        var title = Guid.NewGuid().ToString("N");
        var product = new CreateProductRequest("picture", title, "Description", 10m, 5);
        var customer = await CreateCustomerAsync();
        var admin = await Factory.GetAdminAsync();

        (await Client.PostAsJsonAsync("/api/Product", product)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await customer.PostAsJsonAsync("/api/Product", product)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await Factory.QueryAsync(db => db.Products.AnyAsync(p => p.Title == title))).Should().BeFalse();

        (await admin.PostAsJsonAsync("/api/Product", product)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task DiscountTotal_Should_NeedAnAdmin()
    {
        const string path = "/api/Basket/get-all-discounted-prices";
        var customer = await CreateCustomerAsync();
        var admin = await Factory.GetAdminAsync();

        (await Client.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await customer.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await admin.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Me_Should_TellAdminsFromCustomers()
    {
        (await IsAdminAsync(await Factory.GetAdminAsync())).Should().BeTrue();
        (await IsAdminAsync(await CreateCustomerAsync())).Should().BeFalse();
    }

    [Fact]
    public async Task Register_Should_NotCreateAdmins()
    {
        var response = await Client.PostAsJsonAsync("/api/Account/register",
            new { firstName = "Eve", email = NewEmail(), password = Password, isAdmin = true });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await IsAdminAsync(Client)).Should().BeFalse();
    }

    [Fact]
    public async Task Startup_Should_CreateTheAdminOnce()
    {
        var email = NewEmail();
        await StartWithAdminAsync(email, Password);
        await StartWithAdminAsync(email, "a different password");

        await LoginAsync(Client, email, Password);

        (await IsAdminAsync(Client)).Should().BeTrue();
        (await Factory.QueryAsync(db => db.Users.CountAsync(a => a.Email == email))).Should().Be(1);
    }

    /// <summary>Emails are not confirmed, so anyone could have registered the admin's.</summary>
    [Fact]
    public async Task Startup_Should_NotMakeAnExistingCustomerTheAdmin()
    {
        var email = NewEmail();
        await RegisterAsync(Client, email);

        await StartWithAdminAsync(email, "the admin's password");

        await LoginAsync(Client, email, Password);
        (await IsAdminAsync(Client)).Should().BeFalse();
    }

    [Theory]
    [InlineData("admin-without-password@example.com", null)]
    [InlineData(null, Password)]
    [InlineData("admin-short-password@example.com", "short")]
    public async Task Startup_Should_FailWithoutAUsableAdmin(string? email, string? password)
    {
        var start = () => StartWithAdminAsync(email, password);

        await start.Should().ThrowAsync<InvalidOperationException>().WithMessage("*Admin*");
    }

    [Fact]
    public async Task Startup_Should_WorkWithoutAnAdmin()
    {
        var start = () => StartWithAdminAsync(null, null);

        await start.Should().NotThrowAsync();
    }

    private async Task StartWithAdminAsync(string? email, string? password)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        await new AdminSetup(scope.ServiceProvider.GetRequiredService<UserManager<Account>>(),
            Options.Create(new AdminOptions { Email = email, Password = password }),
            NullLogger<AdminSetup>.Instance).RunAsync();
    }

    private static async Task<bool> IsAdminAsync(HttpClient client) =>
        (await QueryAsync(client, "{ me { isAdmin } }")).GetProperty("me").GetProperty("isAdmin").GetBoolean();
}
