using System.Text.Json;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Shop.Domain.Entities;
using Shop.Domain.Enums;
using Shop.Domain.ValueObjects;

namespace Shop.Tests.Api;

public class GraphQLTests(ShopApiFactory factory) : ApiTestBase(factory)
{
    [Fact]
    public async Task Product_Should_ShowPriceAndCurrentStock()
    {
        var product = await CreateProductAsync(price: 12.5m, stock: 5);
        var customer = await CreateCustomerAsync();
        await AddItemAsync(customer, await CreateBasketAsync(customer), product, 2);

        var data = await QueryAsync(Client, $$"""{ product(id: "{{product}}") { id title description picture price stock } }""");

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
            var data = await QueryAsync(Client,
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
        await QueryAsync(Client, "{ products(first: 50) { nodes { id } } }");
        var error = await QueryErrorAsync(Client, "{ products(first: 51) { nodes { id } } }");

        error.GetProperty("message").GetString().Should().Contain("maximum allowed items per page");
    }

    [Fact]
    public async Task Payments_Should_BeReadable_FromTheCheckoutToTheOrder()
    {
        const string fields = "id status amount address { name street postalCode city country }";
        var customer = await CreateCustomerAsync();
        var basket = await CreateBasketAsync(customer);
        await AddItemAsync(customer, basket, await CreateProductAsync(price: 12.5m, stock: 5), 2);
        var url = await StartPayingAsync(customer, basket);
        var id = PaymentIdOf(url);
        var query = $$"""{ payment(id: "{{id}}") { {{fields}} } openPayment { {{fields}} } orders { payment { status amount } } }""";

        var before = await QueryAsync(customer, query);
        await RunningPayments.PayAsync(url);
        await CheckAsync(customer, id);
        var after = await QueryAsync(customer, query);

        var open = $$$"""{"id":"{{{id}}}","status":"OPEN","amount":25.00,"address":{"name":"Sara Miller","street":"12 Lake Road","postalCode":"K1A 0B1","city":"Ottawa","country":"Canada"}}""";
        before.GetProperty("payment").GetRawText().Should().Be(open);
        before.GetProperty("openPayment").GetRawText().Should().Be(open);
        after.GetRawText().Should().Be(
            $$$"""{"payment":{"id":"{{{id}}}","status":"COMPLETED","amount":25.00,"address":null},"openPayment":null,"orders":[{"payment":{"status":"COMPLETED","amount":25.00}}]}""");
    }

    [Fact]
    public async Task AFreeOrder_Should_HaveNoPayment()
    {
        var customer = await CreateCustomerAsync();
        var basket = await CreateBasketAsync(customer);
        await AddItemAsync(customer, basket, await CreateProductAsync(price: 0m, stock: 5), 1);

        (await CheckoutAsync(customer, basket)).EnsureSuccessStatusCode();

        (await QueryAsync(customer, "{ orders { payment { status } } }")).GetRawText().Should().Be("""{"orders":[{"payment":null}]}""");
    }

    [Fact]
    public async Task ReturnedPayments_Should_ShowMoneyThatWentBack_WithoutAnOrder_ForThirtyDays()
    {
        var customer = await CreateCustomerAsync();
        var basket = await BuyAsync(customer, await CreateProductAsync(price: 10m, stock: 5), 1);
        var customerId = await Factory.QueryAsync(db => db.Baskets.Where(b => b.Id == basket).Select(b => b.CustomerId).SingleAsync());
        var expected = new List<string>();
        await Factory.QueryAsync(async db =>
        {
            // Cancelling will return this one's money too. The page shows that at its order.
            await db.Payments.Where(p => p.BasketId == basket).ExecuteUpdateAsync(set => set
                .SetProperty(p => p.Status, PaymentStatus.Returned).SetProperty(p => p.ReturningSince, DateTimeOffset.UtcNow));
            foreach (var (days, isReturned) in new[] { (31, true), (29, true), (0, false) })
            {
                var payment = new Payment(customerId, Guid.NewGuid(), new Price(20m + days), TestAddress.Home, DateTimeOffset.UtcNow);
                payment.Refuse();
                if (isReturned) payment.ConfirmReturned();
                else payment.TryReturnLater(DateTimeOffset.UtcNow);
                payment.ClearDomainEvents();
                db.Add(payment).Property(p => p.ReturningSince).CurrentValue = DateTimeOffset.UtcNow.AddDays(-days);
                if (days < 30) expected.Insert(0, $$"""{"id":"{{payment.Id}}","status":"{{(isReturned ? "RETURNED" : "RETURNING")}}","amount":{{20 + days}}.00,"hasOrder":false}""");
            }
            return await db.SaveChangesAsync();
        });

        var data = await QueryAsync(customer, "{ returnedPayments { id status amount hasOrder } }");

        data.GetProperty("returnedPayments").GetRawText().Should().Be($"[{string.Join(",", expected)}]"); // the newest first
        await Factory.QueryAsync(db => db.Payments.Where(p => p.CustomerId == customerId && p.Status == PaymentStatus.Returning)
            .ExecuteDeleteAsync()); // or the health gets worse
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
        var data = await QueryAsync(customer, $$"""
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
        var data = await QueryAsync(customer, $$"""{ orders { {{fields}} } }""");

        var orders = data.GetProperty("orders").EnumerateArray().ToList();
        orders.Select(o => o.GetProperty("totalPrice").GetDecimal()).Should().Equal(190m, 100m);
        var order = orders.Single(o => o.GetProperty("totalPrice").GetDecimal() == 190m);
        var item = order.GetProperty("items").EnumerateArray().Should().ContainSingle().Subject;
        item.GetProperty("productId").GetGuid().Should().Be(product);
        item.GetProperty("quantity").GetInt32().Should().Be(2);

        // Without the offset, browsers would read the date as local time.
        order.GetProperty("createdAt").GetString().Should().MatchRegex(@"(Z|\+00:00)$");

        var id = order.GetProperty("id").GetGuid();
        var single = await QueryAsync(customer, $$"""{ order(id: "{{id}}") { {{fields}} } }""");
        single.GetProperty("order").GetRawText().Should().Be(order.GetRawText());
    }

    [Theory]
    [InlineData("product(id: \"11111111-1111-1111-1111-111111111111\") { id }", "Product not found.")]
    [InlineData("basket(id: \"11111111-1111-1111-1111-111111111111\") { id }", "Basket not found.")]
    [InlineData("order(id: \"11111111-1111-1111-1111-111111111111\") { id }", "Order not found.")]
    public async Task UnknownIds_Should_ReturnNotFoundErrors(string field, string message)
    {
        var error = await QueryErrorAsync(await CreateCustomerAsync(), $"{{ {field} }}");

        error.GetProperty("message").GetString().Should().Be(message);
        error.GetProperty("extensions").GetProperty("code").GetString().Should().Be("NOT_FOUND");
    }

    [Fact]
    public async Task UnknownId_Should_NotHideTheRestOfTheQuery()
    {
        var product = await CreateProductAsync(price: 1m, stock: 1);
        var unknown = Guid.NewGuid();

        var result = await SendAsync(await CreateCustomerAsync(), $$"""
            {
              product(id: "{{product}}") { id }
              basket(id: "{{unknown}}") { id }
              order(id: "{{unknown}}") { id }
            }
            """);

        result.GetProperty("errors").GetArrayLength().Should().Be(2);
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
            o{{i}}: orders { id }
            d{{i}}: activeDiscount { value }
            """);
        var data = await QueryAsync(customer, $"{{ {string.Join('\n', fields)} }}");

        data.EnumerateObject().Should().HaveCount(40);
    }

    [Fact]
    public async Task ActiveDiscount_Should_ShowWhatTheNextPurchaseGets()
    {
        var product = await CreateProductAsync(price: 100m, stock: 10);
        var customer = await CreateCustomerAsync();
        const string query = "{ activeDiscount { title value } }";

        (await QueryAsync(customer, query)).GetProperty("activeDiscount").ValueKind.Should().Be(JsonValueKind.Null);
        await BuyAsync(customer, product, quantity: 1);

        var discount = (await QueryAsync(customer, query)).GetProperty("activeDiscount");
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
        var data = await QueryAsync(Client, "{ __schema { mutationType { name } } }");

        data.GetProperty("__schema").GetProperty("mutationType").ValueKind.Should().Be(JsonValueKind.Null);
    }
}
