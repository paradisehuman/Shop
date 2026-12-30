using System.Net;
using System.Net.Http.Json;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Shop.Controllers;

namespace Shop.Tests.Api;

/// <summary>Customers reach only their own things, and visitors only the products.</summary>
public class AccessTests(ShopApiFactory factory) : ApiTestBase(factory)
{
    [Fact]
    public async Task Visitors_Should_BeAskedToSignIn()
    {
        var product = await CreateProductAsync(price: 10m, stock: 5);
        var basket = await CreateBasketAsync(await CreateCustomerAsync());

        HttpResponseMessage[] responses =
        [
            await Client.PostAsync("/api/Basket", null),
            await AddItemAsync(Client, basket, product, 1),
            await ChangeQuantityAsync(Client, basket, product, 1),
            await Client.DeleteAsync($"/api/Basket?basketId={basket}&productId={product}"),
            await Client.GetAsync($"/api/Basket/get-basket-total-price?basketId={basket}"),
            await CheckoutAsync(Client, basket),
            await Client.GetAsync("/api/Order"),
            await Client.GetAsync($"/api/Order/{Guid.NewGuid()}"),
            await Client.PostAsync($"/api/Order/{Guid.NewGuid()}/ship", null),
            await Client.PostAsJsonAsync($"/api/Order/{Guid.NewGuid()}/returns", new { items = Array.Empty<object>() }),
            await Client.PostAsync($"/api/Order/{Guid.NewGuid()}/returns/{Guid.NewGuid()}/withdraw", null),
            await Client.PostAsync($"/api/Order/{Guid.NewGuid()}/returns/{Guid.NewGuid()}/close", null),
            await Client.PostAsJsonAsync($"/api/Order/{Guid.NewGuid()}/returns/{Guid.NewGuid()}/arrive", new { sellable = Array.Empty<object>() })
        ];

        responses.Should().OnlyContain(r => r.StatusCode == HttpStatusCode.Unauthorized);
        (await StockAsync(product)).Should().Be(5);
    }

    [Theory]
    [InlineData("basket(id: \"11111111-1111-1111-1111-111111111111\") { id }")]
    [InlineData("openBasket { id }")]
    [InlineData("order(id: \"11111111-1111-1111-1111-111111111111\") { id }")]
    [InlineData("orders { id }")]
    [InlineData("activeDiscount { value }")]
    [InlineData("payment(id: \"11111111-1111-1111-1111-111111111111\") { status }")]
    [InlineData("openPayment { id }")]
    [InlineData("returnedPayments { id }")]
    [InlineData("returnsToReceive { nodes { id } }")]
    public async Task Visitors_Should_GetAnErrorForPrivateFields(string field)
    {
        var error = await QueryErrorAsync(Client, $"{{ {field} }}");

        error.GetProperty("message").GetString().Should().Be("Please sign in first.");
        error.GetProperty("extensions").GetProperty("code").GetString().Should().Be("NOT_SIGNED_IN");
    }

    [Fact]
    public async Task SomeoneElsesBasket_Should_LookUnknown_And_StayUnchanged()
    {
        var product = await CreateProductAsync(price: 10m, stock: 5);
        var owner = await CreateCustomerAsync();
        var basket = await CreateBasketAsync(owner);
        await AddItemAsync(owner, basket, product, 2);
        var other = await CreateCustomerAsync();

        const string message = "Basket not found.";
        await ExpectErrorAsync(await AddItemAsync(other, basket, product, 1), 404, message);
        await ExpectErrorAsync(await ChangeQuantityAsync(other, basket, product, 1), 404, message);
        await ExpectErrorAsync(await other.DeleteAsync($"/api/Basket?basketId={basket}&productId={product}"), 404, message);
        await ExpectErrorAsync(await other.GetAsync($"/api/Basket/get-basket-total-price?basketId={basket}"), 404, message);
        await ExpectErrorAsync(await CheckoutAsync(other, basket), 404, message);
        var error = await QueryErrorAsync(other, $$"""{ basket(id: "{{basket}}") { id } }""");
        error.GetProperty("message").GetString().Should().Be(message);

        (await StockAsync(product)).Should().Be(3);
        await PurchaseAsync(owner, basket);
    }

    [Fact]
    public async Task SomeoneElsesPayment_Should_LookUnknown()
    {
        var product = await CreateProductAsync(price: 10m, stock: 5);
        var owner = await CreateCustomerAsync();
        var basket = await CreateBasketAsync(owner);
        await AddItemAsync(owner, basket, product, 2);
        var payment = PaymentIdOf(await StartPayingAsync(owner, basket));
        var other = await CreateCustomerAsync();

        foreach (var id in new[] { payment, Guid.NewGuid() })
        {
            var error = await QueryErrorAsync(other, $$"""{ payment(id: "{{id}}") { address { name } } }""");
            error.GetProperty("message").GetString().Should().Be("Payment not found.");
            error.GetProperty("extensions").GetProperty("code").GetString().Should().Be("NOT_FOUND");
        }

        var data = await QueryAsync(other, "{ openPayment { id } returnedPayments { id } }");
        data.GetProperty("openPayment").ValueKind.Should().Be(System.Text.Json.JsonValueKind.Null);
        data.GetProperty("returnedPayments").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task SomeoneElsesOrder_Should_LookUnknown()
    {
        var product = await CreateProductAsync(price: 10m, stock: 5);
        var owner = await CreateCustomerAsync();
        await BuyAsync(owner, product, quantity: 1);
        var order = (await owner.GetFromJsonAsync<List<OrderResponse>>("/api/Order"))!.Single().Id;
        var other = await CreateCustomerAsync();

        await ExpectErrorAsync(await other.GetAsync($"/api/Order/{order}"), 404, "Order not found.");
        var error = await QueryErrorAsync(other, $$"""{ order(id: "{{order}}") { id } }""");
        error.GetProperty("message").GetString().Should().Be("Order not found.");

        (await other.GetFromJsonAsync<List<OrderResponse>>("/api/Order")).Should().BeEmpty();
        (await QueryAsync(other, "{ orders { id } }")).GetProperty("orders").GetArrayLength().Should().Be(0);
        (await QueryAsync(other, "{ activeDiscount { value } }")).GetProperty("activeDiscount").ValueKind
            .Should().Be(System.Text.Json.JsonValueKind.Null);
    }
}
