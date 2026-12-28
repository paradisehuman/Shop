using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shop.Application.Contracts;
using Shop.Controllers;

namespace Shop.Tests.Api;

/// <summary>What an admin can do with products, and what customers notice of it.</summary>
public class ManageProductsTests(ShopApiFactory factory) : ApiTestBase(factory)
{
    [Fact]
    public async Task Changes_Should_NeedAnAdmin()
    {
        var product = await CreateProductAsync(price: 10m, stock: 5);

        foreach (var (client, expected) in new[]
                 {
                     (Client, HttpStatusCode.Unauthorized),
                     (await CreateCustomerAsync(), HttpStatusCode.Forbidden)
                 })
        {
            (await UpdateAsync(client, product, price: 1m)).StatusCode.Should().Be(expected);
            (await ChangeStockAsync(client, product, 1)).StatusCode.Should().Be(expected);
            (await PutOnSaleAsync(client, product, false)).StatusCode.Should().Be(expected);
        }

        var unchanged = await Factory.QueryAsync(db => db.Products.SingleAsync(p => p.Id == product));
        unchanged.Price.Value.Should().Be(10m);
        unchanged.Stock.Quantity.Should().Be(5);
        unchanged.IsOnSale.Should().BeTrue();
    }

    [Theory]
    [InlineData("allProducts { nodes { id } }")]
    [InlineData("discountTotal")]
    public async Task AdminFields_Should_NeedAnAdmin(string field)
    {
        var query = $"{{ {field} }}";

        ErrorCode(await QueryErrorAsync(Client, query)).Should().Be("NOT_SIGNED_IN");
        ErrorCode(await QueryErrorAsync(await CreateCustomerAsync(), query)).Should().Be("NOT_ALLOWED");
        await QueryAsync(await Factory.GetAdminAsync(), query);
    }

    [Fact]
    public async Task Update_Should_ChangeEverythingButTheStock()
    {
        var admin = await Factory.GetAdminAsync();
        var product = await CreateProductAsync(price: 10m, stock: 5);

        var response = await admin.PutAsJsonAsync($"/api/Product/{product}",
            new UpdateProductRequest("new.svg", "New title", "New description", 12.34m));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var result = (await QueryAsync(Client,
            $$"""{ product(id: "{{product}}") { title description picture price stock isOnSale } }""")).GetProperty("product");
        result.ToString().Should().Be(
            """{"title":"New title","description":"New description","picture":"new.svg","price":12.34,"stock":5,"isOnSale":true}""");
    }

    [Fact]
    public async Task ChangeStock_Should_AddAndRemove_But_NotGoBelowZero()
    {
        var admin = await Factory.GetAdminAsync();
        var product = await CreateProductAsync(price: 10m, stock: 0);

        (await ChangeStockAsync(admin, product, 10)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await ChangeStockAsync(admin, product, -3)).StatusCode.Should().Be(HttpStatusCode.OK);
        await ExpectErrorAsync(await ChangeStockAsync(admin, product, -8), 400, "There are only 7 in stock.");
        await ExpectErrorAsync(await ChangeStockAsync(admin, product, 0), 400, "Enter how many to add or remove.");
        (await ChangeStockAsync(admin, product, int.MinValue)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        (await StockAsync(product)).Should().Be(7);
    }

    [Fact]
    public async Task ChangeStock_Should_LoseNothing_While_CustomersBuy()
    {
        var admin = await Factory.GetAdminAsync();
        var product = await CreateProductAsync(price: 10m, stock: 100);
        var customers = await Task.WhenAll(Enumerable.Range(0, 10).Select(async _ =>
        {
            var customer = await CreateCustomerAsync();
            return (Client: customer, Basket: await CreateBasketAsync(customer));
        }));

        var buying = customers.Select(c => AddItemAsync(c.Client, c.Basket, product, 1)).ToList();
        var stocking = Enumerable.Range(0, 10).Select(_ => ChangeStockAsync(admin, product, 5)).ToList();
        var bought = (await Task.WhenAll(buying)).Select(r => r.StatusCode).ToList();
        var stocked = (await Task.WhenAll(stocking)).Select(r => r.StatusCode).ToList();

        bought.Concat(stocked).Should().BeSubsetOf([HttpStatusCode.OK, HttpStatusCode.Conflict]);
        (await StockAsync(product)).Should().Be(100 - bought.Count(s => s == HttpStatusCode.OK)
                                                + 5 * stocked.Count(s => s == HttpStatusCode.OK));
    }

    [Fact]
    public async Task ProductOffSale_Should_DisappearFromTheShop_And_ComeBack()
    {
        var admin = await Factory.GetAdminAsync();
        // The first of all titles, so it is on the first page.
        var product = await CreateProductAsync(price: 10m, stock: 5, title: $" {Guid.NewGuid()}");
        var customer = await CreateCustomerAsync();
        var basket = await CreateBasketAsync(customer);
        await AddItemAsync(customer, basket, product, 1);

        (await PutOnSaleAsync(admin, product, false)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await IdsAsync(customer, "products")).Should().NotContain(product);
        (await IdsAsync(admin, "products")).Should().NotContain(product);
        (await IdsAsync(admin, "allProducts")).Should().Contain(product);
        var query = $$"""{ product(id: "{{product}}") { isOnSale } }""";
        ErrorCode(await QueryErrorAsync(customer, query)).Should().Be("NOT_FOUND");
        (await QueryAsync(admin, query)).GetProperty("product").GetProperty("isOnSale").GetBoolean().Should().BeFalse();
        (await QueryAsync(customer, "{ openBasket { items { product { isOnSale } } } }")).GetProperty("openBasket")
            .GetProperty("items")[0].GetProperty("product").GetProperty("isOnSale").GetBoolean().Should().BeFalse();

        (await PutOnSaleAsync(admin, product, true)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await IdsAsync(customer, "products")).Should().Contain(product);
    }

    [Fact]
    public async Task PriceChange_Should_ReachTheBasketOnlyAfterItsReservation()
    {
        var admin = await Factory.GetAdminAsync();
        var product = await CreateProductAsync(price: 10m, stock: 5);
        var customer = await CreateCustomerAsync();
        var basket = await CreateBasketAsync(customer);
        await AddItemAsync(customer, basket, product, 2);

        await UpdateAsync(admin, product, price: 15m);
        (await OpenBasketAsync(customer)).Should().Be("""{"totalPrice":20.00,"items":[{"unitPrice":10.00}]}""");

        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IBasketService>()
                .ReleaseInactiveBasketAsync(basket, DateTimeOffset.UtcNow.AddMinutes(1));
        }
        (await OpenBasketAsync(customer)).Should().Be("""{"totalPrice":30.00,"items":[{"unitPrice":15.00}]}""");

        await ExpectErrorAsync(await CheckoutAsync(customer, basket, expectedTotal: 20m), 400,
            "The total has changed. Nothing was bought. Check the new total and try again.");
        (await StockAsync(product)).Should().Be(5);
        (await CheckoutAsync(customer, basket, expectedTotal: 30m)).StatusCode.Should().Be(HttpStatusCode.OK);

        await UpdateAsync(admin, product, price: 99m);
        var order = (await customer.GetFromJsonAsync<List<OrderResponse>>("/api/Order"))!.Single();
        order.TotalPrice.Should().Be(30m);
        order.Items.Single().UnitPrice.Should().Be(15m);
        (await customer.GetFromJsonAsync<decimal>($"/api/Basket/get-basket-total-price?basketId={basket}")).Should().Be(30m);
    }

    /// <summary>The check of the expected total has to round like SQL Server does when it stores the order.</summary>
    [Fact]
    public async Task ExpectedTotal_Should_BeTheStoredTotal()
    {
        var product = await CreateProductAsync(price: 19.9m, stock: 5);
        var customer = await CreateCustomerAsync();
        await BuyAsync(customer, product, quantity: 1);
        var basket = await CreateBasketAsync(customer);
        await AddItemAsync(customer, basket, product, 1);

        (await CheckoutAsync(customer, basket, expectedTotal: 18.91m)).StatusCode.Should().Be(HttpStatusCode.OK); // 18.905

        (await customer.GetFromJsonAsync<List<OrderResponse>>("/api/Order"))![0].TotalPrice.Should().Be(18.91m);
    }

    [Fact]
    public async Task DiscountTotal_Should_BeTheSameInGraphQL()
    {
        var admin = await Factory.GetAdminAsync();
        var product = await CreateProductAsync(price: 100m, stock: 5);
        var customer = await CreateCustomerAsync();
        await BuyAsync(customer, product, quantity: 1);
        await BuyAsync(customer, product, quantity: 1);

        var total = (await QueryAsync(admin, "{ discountTotal }")).GetProperty("discountTotal").GetDecimal();

        total.Should().BeGreaterThanOrEqualTo(5m)
            .And.Be(await admin.GetFromJsonAsync<decimal>("/api/Basket/get-all-discounted-prices"));
    }

    [Fact]
    public async Task DiscountTotal_Should_BeWhatCustomersSaved_ToTheCent()
    {
        const string path = "/api/Basket/get-all-discounted-prices";
        var admin = await Factory.GetAdminAsync();
        var product = await CreateProductAsync(price: 9.95m, stock: 5);
        var customer = await CreateCustomerAsync();
        await BuyAsync(customer, product, quantity: 1);
        var before = await admin.GetFromJsonAsync<decimal>(path);

        await BuyAsync(customer, product, quantity: 2);

        // They paid 18.91 for 19.90. The discount of 0.995 was rounded with the total.
        (await admin.GetFromJsonAsync<decimal>(path) - before).Should().Be(0.99m);
    }

    [Fact]
    public async Task UnknownProduct_Should_Return404()
    {
        var admin = await Factory.GetAdminAsync();
        var unknown = Guid.NewGuid();

        await ExpectErrorAsync(await UpdateAsync(admin, unknown, price: 1m), 404, "Product not found.");
        await ExpectErrorAsync(await ChangeStockAsync(admin, unknown, 1), 404, "Product not found.");
        await ExpectErrorAsync(await PutOnSaleAsync(admin, unknown, true), 404, "Product not found.");
    }

    [Theory]
    [InlineData("""{ "picture": "p", "title": "t", "description": "d" }""")]
    [InlineData("""{ "picture": "p", "title": " ", "description": "d", "price": 1 }""")]
    [InlineData("""{ "picture": "p", "title": "t", "description": "d", "price": -1 }""")]
    public async Task InvalidUpdate_Should_Return400(string body)
    {
        var product = await CreateProductAsync(price: 10m, stock: 5);

        var response = await (await Factory.GetAdminAsync())
            .PutAsync($"/api/Product/{product}", new StringContent(body, null, "application/json"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task NewProduct_Should_NeedATitle()
    {
        var response = await (await Factory.GetAdminAsync())
            .PostAsJsonAsync("/api/Product", new CreateProductRequest("picture", " ", "Description", 10m, 5));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    private static Task<HttpResponseMessage> UpdateAsync(HttpClient client, Guid product, decimal price) =>
        client.PutAsJsonAsync($"/api/Product/{product}", new UpdateProductRequest("picture", "Product", "Description", price));

    private static Task<HttpResponseMessage> ChangeStockAsync(HttpClient client, Guid product, int change) =>
        client.PostAsJsonAsync($"/api/Product/{product}/change-stock", new ChangeStockRequest(change));

    private static Task<HttpResponseMessage> PutOnSaleAsync(HttpClient client, Guid product, bool isOnSale) =>
        client.PutAsJsonAsync($"/api/Product/{product}/on-sale", new PutOnSaleRequest(isOnSale));

    private static async Task<List<Guid>> IdsAsync(HttpClient client, string field) =>
        (await QueryAsync(client, $"{{ {field}(first: 50) {{ nodes {{ id }} }} }}")).GetProperty(field).GetProperty("nodes")
        .EnumerateArray().Select(p => p.GetProperty("id").GetGuid()).ToList();

    private static async Task<string> OpenBasketAsync(HttpClient customer) =>
        (await QueryAsync(customer, "{ openBasket { totalPrice items { unitPrice } } }")).GetProperty("openBasket").ToString();

    private static string? ErrorCode(JsonElement error) => error.GetProperty("extensions").GetProperty("code").GetString();
}
