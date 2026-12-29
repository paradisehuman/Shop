using System.Net;
using System.Net.Http.Json;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shop.Application.Contracts;
using Shop.Controllers;
using Shop.Domain.Contracts;
using Shop.Domain.Exceptions;

namespace Shop.Tests.Api;

/// <summary>Real emails about products that are back. Shop.Tests/StockReminderTests has the rules.</summary>
public class StockReminderTests(ShopApiFactory factory) : ApiTestBase(factory)
{
    [Fact]
    public async Task Restocking_Should_SendEveryoneWaitingOneEmail()
    {
        var product = await CreateProductAsync(price: 10m, stock: 0, title: "Desk lamp");
        var ((sara, saraEmail), (omar, omarEmail), (stopped, stoppedEmail)) =
            (await CreateConfirmedCustomerAsync(), await CreateConfirmedCustomerAsync(), await CreateConfirmedCustomerAsync());
        foreach (var customer in new[] { sara, omar, stopped }) await AskAsync(customer, product);
        for (var i = 0; i < 2; i++) // stopping twice is fine
        {
            (await stopped.DeleteAsync(PathOf(product))).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        (await WaitingForAsync(sara)).Should().Equal(product);
        (await WaitingForAsync(stopped)).Should().BeEmpty();

        await ChangeStockAsync(product, 1);
        await WaitForEmailAsync(saraEmail);
        await WaitForEmailAsync(omarEmail);
        (await WaitingForAsync(sara)).Should().BeEmpty();

        // The second time, nobody is waiting any more.
        await ChangeStockAsync(product, -1);
        await ChangeStockAsync(product, 1);
        await WaitForEventsAsync();
        (await EmailsAsync(saraEmail)).Should().ContainSingle().Which.Text.Should().Contain("Desk lamp is back in stock.");
        (await EmailsAsync(stoppedEmail)).Should().BeEmpty();
    }

    [Theory]
    [InlineData("remove")]
    [InlineData("take fewer")]
    [InlineData("abandon")]
    [InlineData("cancel")]
    [InlineData("put on sale")]
    public async Task EveryWayBack_Should_SendTheEmail(string way)
    {
        var product = await CreateProductAsync(price: 10m, stock: 2);
        var admin = await Factory.GetAdminAsync();
        var buyer = await CreateCustomerAsync();
        var basket = await CreateBasketAsync(buyer);
        (await AddItemAsync(buyer, basket, product, 2)).EnsureSuccessStatusCode();
        var (customer, email) = await CreateConfirmedCustomerAsync();
        await AskAsync(customer, product);

        switch (way)
        {
            case "remove":
                (await buyer.DeleteAsync($"/api/Basket?basketId={basket}&productId={product}")).EnsureSuccessStatusCode();
                break;
            case "take fewer":
                (await ChangeQuantityAsync(buyer, basket, product, 1)).EnsureSuccessStatusCode();
                break;
            case "abandon":
                await Factory.QueryAsync(db => db.Baskets.Where(b => b.Id == basket)
                    .ExecuteUpdateAsync(set => set.SetProperty(b => b.LastChangedAt, DateTimeOffset.UtcNow.AddHours(-1))));
                break;
            case "cancel":
                (await CheckoutAsync(buyer, basket)).EnsureSuccessStatusCode();
                var order = (await buyer.GetFromJsonAsync<List<OrderResponse>>("/api/Order"))!.Single().Id;
                (await buyer.PostAsync($"/api/Order/{order}/cancel", null)).EnsureSuccessStatusCode();
                break;
            case "put on sale":
                await PutOnSaleAsync(false);
                await ChangeStockAsync(product, 1);
                await WaitForEventsAsync();
                (await EmailsAsync(email)).Should().BeEmpty("nobody can buy it yet");
                await PutOnSaleAsync(true);
                break;
        }

        await WaitForEmailAsync(email);

        async Task PutOnSaleAsync(bool isOnSale) =>
            (await admin.PutAsJsonAsync($"/api/Product/{product}/on-sale", new PutOnSaleRequest(isOnSale))).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Asking_Should_NeedASignIn_AndAConfirmedEmail()
    {
        var product = await CreateProductAsync(price: 10m, stock: 0);

        (await Client.PutAsync(PathOf(product), null)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await Client.DeleteAsync(PathOf(product))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await QueryErrorAsync(Client, "{ stockReminders }")).GetProperty("extensions").GetProperty("code").GetString()
            .Should().Be("NOT_SIGNED_IN");

        await ExpectErrorAsync(await (await CreateCustomerAsync()).PutAsync(PathOf(product), null), 400,
            "Please confirm your email first. Then we can write to you.");
        var (customer, _) = await CreateConfirmedCustomerAsync();
        await ExpectErrorAsync(await customer.PutAsync(PathOf(Guid.NewGuid()), null), 404, "Product not found.");
    }

    [Fact]
    public async Task AskingManyTimesAtOnce_Should_CountOnce()
    {
        var product = await CreateProductAsync(price: 10m, stock: 0);
        var (customer, _) = await CreateConfirmedCustomerAsync();

        var answers = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => customer.PutAsync(PathOf(product), null)));

        answers.Should().OnlyContain(a => a.StatusCode == HttpStatusCode.OK);
        (await WaitingForAsync(customer)).Should().Equal(product);
    }

    [Fact]
    public async Task ManyCustomersAtOnce_Should_AllBeRemembered()
    {
        var product = await CreateProductAsync(price: 10m, stock: 0);
        var customers = new List<HttpClient>();
        for (var i = 0; i < 8; i++) customers.Add((await CreateConfirmedCustomerAsync()).Client);

        var answers = await Task.WhenAll(customers.Select(c => c.PutAsync(PathOf(product), null)));

        answers.Should().OnlyContain(a => a.StatusCode == HttpStatusCode.OK);
        (await Factory.QueryAsync(db => db.StockReminders.CountAsync(r => r.ProductId == product))).Should().Be(8);
    }

    [Fact]
    public async Task ARestockWhileACustomerAsks_Should_NotBeMissed()
    {
        var product = await CreateProductAsync(price: 10m, stock: 0);
        var (customer, email) = await CreateConfirmedCustomerAsync();
        var customerId = await Factory.QueryAsync(db => db.Users.Where(a => a.Email == email).Select(a => a.CustomerId).SingleAsync());
        await using var scope = Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<IProductRepository>().GetById(product); // the request reads "sold out"

        await ChangeStockAsync(product, 1);

        // Too late to wait for it: the customer has to hear that it is back instead of waiting for nothing.
        var ask = () => scope.ServiceProvider.GetRequiredService<IStockReminderService>().AskAsync(product, customerId);
        await ask.Should().ThrowAsync<BusinessRuleException>().WithMessage("Product is in stock.");
        (await WaitingForAsync(customer)).Should().BeEmpty();
    }

    private static string PathOf(Guid product) => $"/api/Product/{product}/reminder";

    private static async Task AskAsync(HttpClient customer, Guid product) =>
        (await customer.PutAsync(PathOf(product), null)).StatusCode.Should().Be(HttpStatusCode.OK);

    private static async Task<List<Guid>> WaitingForAsync(HttpClient customer) =>
        (await QueryAsync(customer, "{ stockReminders }")).GetProperty("stockReminders").EnumerateArray().Select(id => id.GetGuid()).ToList();

    private async Task ChangeStockAsync(Guid product, int change) =>
        (await (await Factory.GetAdminAsync()).PostAsJsonAsync($"/api/Product/{product}/change-stock", new ChangeStockRequest(change)))
        .EnsureSuccessStatusCode();

    private async Task<List<ReceivedEmail>> EmailsAsync(string email) =>
        (await Factory.ReadEmailsAsync(email)).Where(e => e.Subject == "A product you wanted is back").ToList();

    private Task WaitForEmailAsync(string email) => WaitUntilAsync(async () => (await EmailsAsync(email)).Count == 1);

    /// <summary>Until everything that has happened so far is handled, and its emails are sent.</summary>
    private async Task WaitForEventsAsync()
    {
        var product = await CreateProductAsync(price: 10m, stock: 0);
        var (customer, email) = await CreateConfirmedCustomerAsync();
        await AskAsync(customer, product);
        await ChangeStockAsync(product, 1);
        await WaitForEmailAsync(email);
    }

    private async Task<(HttpClient Client, string Email)> CreateConfirmedCustomerAsync()
    {
        var (customer, email) = (Factory.CreateClient(), NewEmail());
        (await RegisterAsync(customer, email)).StatusCode.Should().Be(HttpStatusCode.OK);
        await Factory.QueryAsync(db => db.Users.Where(a => a.Email == email)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.EmailConfirmed, true)));
        return (customer, email);
    }
}
