using System.Net;
using System.Net.Http.Json;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Shop.Controllers;

namespace Shop.Tests.Api;

/// <summary>The email that arrives after a purchase. Shop.Tests/OrderEmailTests has its details.</summary>
public class OrderEmailTests(ShopApiFactory factory) : ApiTestBase(factory)
{
    [Fact]
    public async Task EachPurchase_Should_SendOneEmail_WithTheTotalOfTheOrder()
    {
        var (customer, email) = await CreateConfirmedCustomerAsync();
        var product = await CreateProductAsync(price: 10.10m, stock: 5, title: "Lamp");

        await BuyAsync(customer, product, 1);
        await BuyAsync(customer, product, 3); // 5% off, and soon after the first

        var orders = (await customer.GetFromJsonAsync<List<OrderResponse>>("/api/Order"))!;
        orders.Should().HaveCount(2);
        await WaitUntilAsync(async () => (await OrderEmailsAsync(email)).Count == 2);
        var emails = await OrderEmailsAsync(email);
        Find(orders[1].Id).Text.Should().Contain("1 × Lamp: $10.10\nTotal: $10.10");
        Find(orders[0].Id).Text.Should().Contain("3 × Lamp: $30.30\nDiscount: -$1.51\nTotal: $28.79");

        ReceivedEmail Find(Guid order) =>
            emails.Should().ContainSingle(e => e.Subject == $"Your order {order.ToString().Substring(0, 8)} at Shop").Subject;
    }

    [Fact]
    public async Task TheEmail_Should_ListTheItems_LikeThePageWithTheOrders()
    {
        var (customer, email) = await CreateConfirmedCustomerAsync();
        var basket = await CreateBasketAsync(customer);
        foreach (var title in new[] { "Lamp", "Desk", "Mug", "Chair", "Bag" })
        {
            (await AddItemAsync(customer, basket, await CreateProductAsync(price: 10m, stock: 1, title), 1)).EnsureSuccessStatusCode();
        }

        (await CheckoutAsync(customer, basket)).EnsureSuccessStatusCode();

        var data = await QueryAsync(customer, "{ orders { items { productTitle } } }"); // what the page asks for
        var titles = data.GetProperty("orders")[0].GetProperty("items").EnumerateArray()
            .Select(i => i.GetProperty("productTitle").GetString()).ToList();
        titles.Should().HaveCount(5);
        await WaitUntilAsync(async () => (await OrderEmailsAsync(email)).Count == 1);
        (await OrderEmailsAsync(email))[0].Text.Should().Contain(string.Join("\n", titles.Select(t => $"1 × {t}: $10.00")));
    }

    private async Task<(HttpClient Client, string Email)> CreateConfirmedCustomerAsync()
    {
        var (customer, email) = (Factory.CreateClient(), NewEmail());
        (await RegisterAsync(customer, email)).StatusCode.Should().Be(HttpStatusCode.OK);
        await Factory.QueryAsync(db => db.Users.Where(a => a.Email == email)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.EmailConfirmed, true)));
        return (customer, email);
    }

    private async Task<List<ReceivedEmail>> OrderEmailsAsync(string email) =>
        (await Factory.ReadEmailsAsync(email)).Where(e => e.Subject.StartsWith("Your order")).ToList();
}
