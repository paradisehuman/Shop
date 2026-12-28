using System.Net;
using System.Net.Http.Json;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Shop.Controllers;

namespace Shop.Tests.Api;

public class ApiTests(ShopApiFactory factory) : ApiTestBase(factory)
{
    [Fact]
    public async Task Purchase_Should_CreateReadableOrders_And_DiscountTheSecond()
    {
        var product = await CreateProductAsync(price: 100m, stock: 10);
        var customer = await CreateCustomerAsync();

        var first = await BuyAsync(customer, product, quantity: 1);
        await BuyAsync(customer, product, quantity: 2);

        (await customer.GetFromJsonAsync<decimal>($"/api/Basket/get-basket-total-price?basketId={first}"))
            .Should().Be(100m);
        var orders = await customer.GetFromJsonAsync<List<OrderResponse>>("/api/Order");
        orders!.Select(o => o.TotalPrice).Should().Equal(190m, 100m);

        var order = orders!.Single(o => o.TotalPrice == 190m);
        order.Items.Should().ContainSingle().Which.Should().Be(new OrderItemResponse(product, "Product", 100m, 2));
        order.CreatedAt.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
        order.CreatedAt.Offset.Should().Be(TimeSpan.Zero);
        (await customer.GetFromJsonAsync<OrderResponse>($"/api/Order/{order.Id}")).Should().BeEquivalentTo(order);
        (await StockAsync(product)).Should().Be(7);
        (await (await Factory.GetAdminAsync()).GetFromJsonAsync<decimal>("/api/Basket/get-all-discounted-prices"))
            .Should().BeGreaterThanOrEqualTo(10m);
    }

    [Fact]
    public async Task RemovingItem_Should_ReturnStock()
    {
        var product = await CreateProductAsync(price: 10m, stock: 5);
        var customer = await CreateCustomerAsync();
        var basket = await CreateBasketAsync(customer);
        (await AddItemAsync(customer, basket, product, 3)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await StockAsync(product)).Should().Be(2);

        var response = await customer.DeleteAsync($"/api/Basket?basketId={basket}&productId={product}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await StockAsync(product)).Should().Be(5);
    }

    [Fact]
    public async Task ChangingAQuantity_Should_SetTheNumber()
    {
        var product = await CreateProductAsync(price: 10m, stock: 5);
        var customer = await CreateCustomerAsync();
        var basket = await CreateBasketAsync(customer);
        await AddItemAsync(customer, basket, product, 1);

        (await ChangeQuantityAsync(customer, basket, product, 4)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await StockAsync(product)).Should().Be(1);
        await ExpectErrorAsync(await ChangeQuantityAsync(customer, basket, product, 6), 400, "You can have at most 5 of Product.");
        (await ChangeQuantityAsync(customer, basket, product, 2)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await StockAsync(product)).Should().Be(3);
        (await customer.GetFromJsonAsync<decimal>($"/api/Basket/get-basket-total-price?basketId={basket}")).Should().Be(20m);
    }

    [Fact]
    public async Task TheSameQuantityManyTimesAtOnce_Should_CountOnce()
    {
        var product = await CreateProductAsync(price: 10m, stock: 50);
        var customer = await CreateCustomerAsync();
        var basket = await CreateBasketAsync(customer);
        await AddItemAsync(customer, basket, product, 1);

        var responses = await Task.WhenAll(Enumerable.Range(0, 15).Select(_ => ChangeQuantityAsync(customer, basket, product, 4)));

        responses.Select(r => r.StatusCode).Should().Contain(HttpStatusCode.OK)
            .And.BeSubsetOf([HttpStatusCode.OK, HttpStatusCode.Conflict]);
        (await StockAsync(product)).Should().Be(46);
    }

    [Fact]
    public async Task ChangingAQuantity_Should_NeedANumber()
    {
        var customer = await CreateCustomerAsync();

        var response = await customer.PutAsJsonAsync($"/api/Basket/{Guid.NewGuid()}/items/{Guid.NewGuid()}", new { });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task UnknownIds_Should_Return404()
    {
        var unknown = Guid.NewGuid();
        var customer = await CreateCustomerAsync();
        var basket = await CreateBasketAsync(customer);

        await ExpectErrorAsync(await customer.GetAsync($"/api/Order/{unknown}"), 404, "Order not found.");
        await ExpectErrorAsync(await AddItemAsync(customer, basket, unknown, 1), 404, "Product not found.");
        await ExpectErrorAsync(await ChangeQuantityAsync(customer, basket, unknown, 1), 404, "Item not found in the basket.");
        await ExpectErrorAsync(await CheckoutAsync(customer, unknown), 404, "Basket not found.");
    }

    [Fact]
    public async Task BrokenRules_Should_Return400()
    {
        var product = await CreateProductAsync(price: 10m, stock: 1);
        var customer = await CreateCustomerAsync();
        var basket = await CreateBasketAsync(customer);

        await ExpectErrorAsync(await CheckoutAsync(customer, basket), 400,
            "Cannot check out an empty or completed basket.");
        await ExpectErrorAsync(await AddItemAsync(customer, basket, product, 2), 400, "Insufficient stock for product Product");
        await ExpectErrorAsync(await AddItemAsync(customer, basket, product, 0), 400, "Quantity must be greater than zero.");
        await ExpectErrorAsync(
            await (await Factory.GetAdminAsync()).PostAsJsonAsync("/api/Product", new CreateProductRequest("p", "t", "d", -1m, 1)),
            400, "Price cannot be negative.");
    }

    [Theory]
    [InlineData("/api/Product", """{ "picture": "p", "title": "t", "description": "d", "stock": 1 }""")]
    [InlineData("/api/Account/register", "{}")]
    [InlineData("/checkout", """{ "basketId": "not-an-id" }""")]
    [InlineData("/checkout", """{ "basketId": "11111111-1111-1111-1111-111111111111" }""")]
    [InlineData("/checkout", "not json")]
    public async Task InvalidBody_Should_Return400(string path, string body)
    {
        var admin = await Factory.GetAdminAsync(); // may call all of them

        var response = await admin.PostAsync(path, new StringContent(body, null, "application/json"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task ParallelRequests_Should_SellTheLastItemOnce()
    {
        var product = await CreateProductAsync(price: 10m, stock: 1);
        var customer = await CreateCustomerAsync();
        var baskets = new List<Guid>();
        for (var i = 0; i < 15; i++) baskets.Add(await CreateBasketAsync(customer));

        var responses = await Task.WhenAll(baskets.Select(basket => AddItemAsync(customer, basket, product, 1)));

        // The others find the stock empty (400) or lose the race (409), depending on timing.
        responses.Count(r => r.StatusCode == HttpStatusCode.OK).Should().Be(1);
        responses.Select(r => r.StatusCode).Should()
            .BeSubsetOf([HttpStatusCode.OK, HttpStatusCode.BadRequest, HttpStatusCode.Conflict]);
        (await StockAsync(product)).Should().Be(0);
    }

    [Fact]
    public async Task PurchaseEvents_Should_TravelThroughRabbitMq()
    {
        const string consumer = "BasketCompletedEventConsumer";
        var before = await Factory.QueryAsync(db => db.InboxMessages.CountAsync(m => m.Consumer == consumer));

        await BuyAsync(await CreateCustomerAsync(), await CreateProductAsync(price: 10m, stock: 1), quantity: 1);

        // The consumer records the event in the inbox once it arrives.
        var handled = before;
        for (var i = 0; i < 100 && handled == before; i++)
        {
            await Task.Delay(200);
            handled = await Factory.QueryAsync(db => db.InboxMessages.CountAsync(m => m.Consumer == consumer));
        }

        handled.Should().BeGreaterThan(before);
    }
}
