using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;

namespace Shop.Tests.Api;

public class GraphQLTests(ShopApiFactory factory) : ApiTestBase(factory)
{
    [Fact]
    public async Task Product_Should_ShowPriceAndCurrentStock()
    {
        var product = await CreateProductAsync(price: 12.5m, stock: 5);
        await AddItemAsync(await CreateBasketAsync(await CreateCustomerAsync()), product, 2);

        var data = await QueryAsync($$"""{ product(id: "{{product}}") { id title description picture price stock } }""");

        var result = data.GetProperty("product");
        result.GetProperty("id").GetGuid().Should().Be(product);
        result.GetProperty("title").GetString().Should().Be("Product");
        result.GetProperty("description").GetString().Should().Be("Description");
        result.GetProperty("picture").GetString().Should().Be("picture");
        result.GetProperty("price").GetDecimal().Should().Be(12.5m);
        result.GetProperty("stock").GetInt32().Should().Be(3);
    }

    [Fact]
    public async Task Products_Should_ReturnEveryProductOnce_When_ReadPageByPage()
    {
        // The same title three times: the order must still be stable from page to page.
        var created = new List<Guid>();
        for (var i = 0; i < 3; i++) created.Add(await CreateProductAsync(price: 1m, stock: 1, title: "Same title"));

        var read = new List<Guid>();
        string? cursor = null;
        bool hasNextPage;
        do
        {
            var after = cursor is null ? "" : $", after: \"{cursor}\"";
            var data = await QueryAsync(
                $$"""{ products(first: 2{{after}}) { nodes { id } pageInfo { hasNextPage endCursor } } }""");
            var page = data.GetProperty("products");
            var ids = page.GetProperty("nodes").EnumerateArray().Select(p => p.GetProperty("id").GetGuid()).ToList();
            ids.Count.Should().BeInRange(1, 2);
            read.AddRange(ids);
            hasNextPage = page.GetProperty("pageInfo").GetProperty("hasNextPage").GetBoolean();
            cursor = page.GetProperty("pageInfo").GetProperty("endCursor").GetString();
        } while (hasNextPage);

        read.Should().OnlyHaveUniqueItems().And.Contain(created);
    }

    [Fact]
    public async Task Products_Should_RefuseMoreThan50PerPage()
    {
        await QueryAsync("{ products(first: 50) { nodes { id } } }");
        var error = await QueryErrorAsync("{ products(first: 51) { nodes { id } } }");

        error.GetProperty("message").GetString().Should().Contain("maximum allowed items per page");
    }

    [Fact]
    public async Task Basket_Should_ShowItemsDiscountAndTotal()
    {
        var product = await CreateProductAsync(price: 100m, stock: 10);
        var customer = await CreateCustomerAsync();
        await BuyAsync(customer, product, quantity: 1);
        var discounted = await BuyAsync(customer, product, quantity: 2);
        var active = await CreateBasketAsync(customer);

        const string fields = "status totalPrice discount { title value } items { quantity unitPrice isReserved product { id title } }";
        var data = await QueryAsync($$"""
            {
              discounted: basket(id: "{{discounted}}") { {{fields}} }
              active: basket(id: "{{active}}") { {{fields}} }
            }
            """);

        var basket = data.GetProperty("discounted");
        basket.GetProperty("status").GetString().Should().Be("COMPLETED");
        basket.GetProperty("totalPrice").GetDecimal().Should().Be(190m);
        basket.GetProperty("discount").GetProperty("value").GetDecimal().Should().Be(0.05m);
        var item = basket.GetProperty("items").EnumerateArray().Should().ContainSingle().Subject;
        item.GetProperty("quantity").GetInt32().Should().Be(2);
        item.GetProperty("unitPrice").GetDecimal().Should().Be(100m);
        item.GetProperty("isReserved").GetBoolean().Should().BeTrue();
        item.GetProperty("product").GetProperty("id").GetGuid().Should().Be(product);

        data.GetProperty("active").GetProperty("status").GetString().Should().Be("ACTIVE");
        data.GetProperty("active").GetProperty("discount").ValueKind.Should().Be(JsonValueKind.Null);
        data.GetProperty("active").GetProperty("items").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task Orders_Should_BeReadable_OneByOneAndByCustomer()
    {
        var product = await CreateProductAsync(price: 100m, stock: 10);
        var customer = await CreateCustomerAsync();
        await BuyAsync(customer, product, quantity: 1);
        await BuyAsync(customer, product, quantity: 2);

        const string fields = "id customerId createdAt totalPrice items { productId productTitle unitPrice quantity }";
        var data = await QueryAsync($$"""{ orders(customerId: "{{customer}}") { {{fields}} } }""");

        var orders = data.GetProperty("orders").EnumerateArray().ToList();
        orders.Select(o => o.GetProperty("totalPrice").GetDecimal()).Should().Equal(190m, 100m);
        var order = orders.Single(o => o.GetProperty("totalPrice").GetDecimal() == 190m);
        var item = order.GetProperty("items").EnumerateArray().Should().ContainSingle().Subject;
        item.GetProperty("productId").GetGuid().Should().Be(product);
        item.GetProperty("quantity").GetInt32().Should().Be(2);

        // Without the offset, browsers would read the date as local time.
        order.GetProperty("createdAt").GetString().Should().MatchRegex(@"(Z|\+00:00)$");

        var id = order.GetProperty("id").GetGuid();
        var single = await QueryAsync($$"""{ order(id: "{{id}}") { {{fields}} } }""");
        single.GetProperty("order").GetRawText().Should().Be(order.GetRawText());
    }

    [Theory]
    [InlineData("product(id: \"11111111-1111-1111-1111-111111111111\") { id }", "Product not found.")]
    [InlineData("basket(id: \"11111111-1111-1111-1111-111111111111\") { id }", "Basket not found.")]
    [InlineData("order(id: \"11111111-1111-1111-1111-111111111111\") { id }", "Order not found.")]
    [InlineData("orders(customerId: \"11111111-1111-1111-1111-111111111111\") { id }", "Customer not found.")]
    public async Task UnknownIds_Should_ReturnNotFoundErrors(string field, string message)
    {
        var error = await QueryErrorAsync($"{{ {field} }}");

        error.GetProperty("message").GetString().Should().Be(message);
        error.GetProperty("extensions").GetProperty("code").GetString().Should().Be("NOT_FOUND");
    }

    [Fact]
    public async Task UnknownId_Should_NotHideTheRestOfTheQuery()
    {
        var product = await CreateProductAsync(price: 1m, stock: 1);
        var unknown = Guid.NewGuid();

        var result = await SendAsync($$"""
            {
              product(id: "{{product}}") { id }
              basket(id: "{{unknown}}") { id }
              order(id: "{{unknown}}") { id }
              orders(customerId: "{{unknown}}") { id }
            }
            """);

        result.GetProperty("errors").GetArrayLength().Should().Be(3);
        var data = result.GetProperty("data");
        data.GetProperty("product").GetProperty("id").GetGuid().Should().Be(product);
        data.GetProperty("basket").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task ManyFieldsInOneQuery_Should_NotShareADbContext()
    {
        // GraphQL resolves these at the same time, and EF Core refuses parallel use of one context.
        var product = await CreateProductAsync(price: 1m, stock: 1);
        var customer = await CreateCustomerAsync();
        var basket = await CreateBasketAsync(customer);

        var fields = Enumerable.Range(0, 10).Select(i => $$"""
            p{{i}}: product(id: "{{product}}") { id }
            b{{i}}: basket(id: "{{basket}}") { id }
            o{{i}}: orders(customerId: "{{customer}}") { id }
            d{{i}}: activeDiscount(customerId: "{{customer}}") { value }
            """);
        var data = await QueryAsync($"{{ {string.Join('\n', fields)} }}");

        data.EnumerateObject().Should().HaveCount(40);
    }

    [Fact]
    public async Task ActiveDiscount_Should_ShowWhatTheNextPurchaseGets()
    {
        var product = await CreateProductAsync(price: 100m, stock: 10);
        var customer = await CreateCustomerAsync();
        var query = $$"""{ activeDiscount(customerId: "{{customer}}") { title value } }""";

        (await QueryAsync(query)).GetProperty("activeDiscount").ValueKind.Should().Be(JsonValueKind.Null);
        await BuyAsync(customer, product, quantity: 1);

        var discount = (await QueryAsync(query)).GetProperty("activeDiscount");
        discount.GetProperty("title").GetString().Should().Be("5% off next purchase");
        discount.GetProperty("value").GetDecimal().Should().Be(0.05m);
    }

    [Fact]
    public async Task Schema_Should_MatchTheCopyInTheWebProject()
    {
        // The UI's types are generated from this copy. The README says how to update it.
        var copy = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "schema.graphql"));

        var schema = await Client.GetStringAsync("/graphql?sdl");

        schema.ReplaceLineEndings().Trim().Should().Be(copy.ReplaceLineEndings().Trim());
    }

    [Fact]
    public async Task Schema_Should_NotOfferChanges()
    {
        var data = await QueryAsync("{ __schema { mutationType { name } } }");

        data.GetProperty("__schema").GetProperty("mutationType").ValueKind.Should().Be(JsonValueKind.Null);
    }

    private async Task<JsonElement> QueryAsync(string query)
    {
        var result = await SendAsync(query);
        result.TryGetProperty("errors", out var errors).Should().BeFalse($"the query should succeed, but got {errors}");
        return result.GetProperty("data");
    }

    private async Task<JsonElement> QueryErrorAsync(string query)
    {
        var result = await SendAsync(query);
        return result.GetProperty("errors").EnumerateArray().Should().ContainSingle().Subject;
    }

    private async Task<JsonElement> SendAsync(string query)
    {
        var response = await Client.PostAsJsonAsync("/graphql", new { query });
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
