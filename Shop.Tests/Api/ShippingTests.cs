using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Shop.Controllers;

namespace Shop.Tests.Api;

/// <summary>From the address at checkout to the email that says that the order is on its way.</summary>
public class ShippingTests(ShopApiFactory factory) : ApiTestBase(factory)
{
    private const string Fields = "id address { name street postalCode city country } shippedAt items { productTitle quantity }";

    [Fact]
    public async Task TheAddress_Should_BeSavedWithTheOrder()
    {
        var customer = await CreateCustomerAsync();
        await BuyAsync(customer, await CreateProductAsync(price: 10m, stock: 5), 1);

        var order = (await customer.GetFromJsonAsync<List<OrderResponse>>("/api/Order"))!.Single();
        order.Address.Should().Be(new AddressResponse("Sara Miller", "12 Lake Road", "K1A 0B1", "Ottawa", "Canada"));
        order.ShippedAt.Should().BeNull();

        var shown = (await QueryAsync(customer, $$"""{ orders { {{Fields}} } }""")).GetProperty("orders")[0];
        shown.GetProperty("address").GetProperty("street").GetString().Should().Be("12 Lake Road");
        shown.GetProperty("shippedAt").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task ABrokenAddress_Should_BuyNothing()
    {
        var customer = await CreateCustomerAsync();
        var basket = await CreateBasketAsync(customer);
        await AddItemAsync(customer, basket, await CreateProductAsync(price: 10m, stock: 5), 1);

        var response = await customer.PostAsJsonAsync("/checkout", new CheckoutRequest(basket, Home with { City = " " }));
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain("Enter a city.");
        await ExpectErrorAsync(
            await customer.PostAsJsonAsync("/checkout", new CheckoutRequest(basket, Home with { City = new string('a', 201) })),
            400, "The city cannot be longer than 200 characters.");

        (await customer.GetFromJsonAsync<List<OrderResponse>>("/api/Order")).Should().BeEmpty();
    }

    [Fact]
    public async Task TheAdmin_Should_SeeTheOldestOrdersFirst_UntilTheyAreShipped()
    {
        var admin = await Factory.GetAdminAsync();
        var customer = await CreateCustomerAsync();
        var product = await CreateProductAsync(price: 10m, stock: 9, title: "Lamp");
        foreach (var quantity in new[] { 1, 2, 3 }) await BuyAsync(customer, product, quantity);
        var ids = (await customer.GetFromJsonAsync<List<OrderResponse>>("/api/Order"))!.Select(o => o.Id).Reverse().ToList();

        var listed = await OrdersToShipAsync(admin, ids);
        listed.Select(o => o.GetProperty("id").GetGuid()).Should().Equal(ids);
        listed[1].GetProperty("address").GetProperty("name").GetString().Should().Be("Sara Miller");
        listed[1].GetProperty("items")[0].GetProperty("quantity").GetInt32().Should().Be(2);

        (await ShipAsync(admin, ids[1])).StatusCode.Should().Be(HttpStatusCode.OK);

        (await OrdersToShipAsync(admin, ids)).Select(o => o.GetProperty("id").GetGuid()).Should().Equal(ids[0], ids[2]);
        var shipped = (await customer.GetFromJsonAsync<OrderResponse>($"/api/Order/{ids[1]}"))!;
        shipped.ShippedAt.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
        shipped.Address.Should().NotBeNull();
        await ExpectErrorAsync(await ShipAsync(admin, ids[1]), 400, "This order is already shipped.");
        await ExpectErrorAsync(await ShipAsync(admin, Guid.NewGuid()), 404, "Order not found.");
    }

    [Fact]
    public async Task Customers_Should_NeitherShipNorSeeWhatToShip()
    {
        var customer = await CreateCustomerAsync();
        await BuyAsync(customer, await CreateProductAsync(price: 10m, stock: 5), 1);
        var order = (await customer.GetFromJsonAsync<List<OrderResponse>>("/api/Order"))!.Single();

        (await ShipAsync(customer, order.Id)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await customer.GetFromJsonAsync<OrderResponse>($"/api/Order/{order.Id}"))!.ShippedAt.Should().BeNull();

        const string query = "{ ordersToShip { nodes { address { name } } } }";
        (await QueryErrorAsync(customer, query)).GetProperty("extensions").GetProperty("code").GetString().Should().Be("NOT_ALLOWED");
        (await QueryErrorAsync(Client, query)).GetProperty("extensions").GetProperty("code").GetString().Should().Be("NOT_SIGNED_IN");
    }

    [Fact]
    public async Task ManyClicksAtOnce_Should_ShipOnce_AndSendOneEmail()
    {
        var admin = await Factory.GetAdminAsync();
        var (customer, email) = (Factory.CreateClient(), NewEmail());
        await RegisterAsync(customer, email);
        await Factory.QueryAsync(db => db.Users.Where(a => a.Email == email)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.EmailConfirmed, true)));
        await BuyAsync(customer, await CreateProductAsync(price: 10m, stock: 5), 1);
        var order = (await customer.GetFromJsonAsync<List<OrderResponse>>("/api/Order"))!.Single();

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => ShipAsync(admin, order.Id)));

        // The others find it shipped (400) or lose the race (409), depending on timing.
        responses.Count(r => r.StatusCode == HttpStatusCode.OK).Should().Be(1);
        await WaitUntilAsync(async () => (await ShippedEmailsAsync(email)).Count > 0);
        await Task.Delay(3000); // another one would arrive with the next round
        (await ShippedEmailsAsync(email)).Should().ContainSingle()
            .Which.Subject.Should().Be($"Your order {order.Id.ToString()[..8]} is on its way");
    }

    private async Task<List<ReceivedEmail>> ShippedEmailsAsync(string email) =>
        (await Factory.ReadEmailsAsync(email)).Where(e => e.Subject.EndsWith("is on its way")).ToList();

    private static Task<HttpResponseMessage> ShipAsync(HttpClient client, Guid order) =>
        client.PostAsync($"/api/Order/{order}/ship", null);

    /// <summary>Reads all pages, because the other tests buy things too, and keeps only the given orders.</summary>
    private static async Task<List<JsonElement>> OrdersToShipAsync(HttpClient admin, List<Guid> ids)
    {
        var orders = new List<JsonElement>();
        string? cursor = null;
        do
        {
            var after = cursor is null ? "" : $", after: \"{cursor}\"";
            var page = (await QueryAsync(admin,
                $$"""{ ordersToShip(first: 50{{after}}) { nodes { {{Fields}} } pageInfo { hasNextPage endCursor } } }""")).GetProperty("ordersToShip");
            orders.AddRange(page.GetProperty("nodes").EnumerateArray());
            cursor = page.GetProperty("pageInfo").GetProperty("hasNextPage").GetBoolean()
                ? page.GetProperty("pageInfo").GetProperty("endCursor").GetString()
                : null;
        } while (cursor is not null);

        return orders.Where(o => ids.Contains(o.GetProperty("id").GetGuid())).ToList();
    }
}
