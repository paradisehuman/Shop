using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Shop.Controllers;
using Shop.Domain.Enums;

namespace Shop.Tests.Api;

/// <summary>Returns over HTTP: who can do what, several requests at once, and the money at the provider.</summary>
public class ReturnTests(ShopApiFactory factory) : ApiTestBase(factory)
{
    [Fact]
    public async Task AReturn_Should_GoFromTheCustomerToTheRefund()
    {
        var customer = await CreateCustomerAsync();
        var (mug, lamp) = (await CreateProductAsync(price: 20m, stock: 5, "Mug"), await CreateProductAsync(price: 60m, stock: 5, "Lamp"));
        await BuyAsync(customer, lamp, 1); // gives the 5% off
        var order = await OrderAsync(customer, (mug, 2), (lamp, 1));
        (await ShownAsync(customer)).GetProperty("returnableUntil").ValueKind.Should().Be(JsonValueKind.Null);
        await ShipAsync(order);

        var parcel = await RegisteredAsync(customer, order, (mug, 1));

        var shown = await ShownAsync(customer);
        shown.GetProperty("returnableUntil").GetDateTimeOffset().Should().BeCloseTo(DateTimeOffset.UtcNow.AddDays(30), TimeSpan.FromMinutes(1));
        var line = shown.GetProperty("returns").EnumerateArray().Should().ContainSingle().Subject;
        line.GetProperty("id").GetGuid().Should().Be(parcel);
        line.GetProperty("status").GetString().Should().Be("EXPECTED");
        line.GetProperty("amount").GetDecimal().Should().Be(19m);
        line.GetProperty("items").GetRawText().Should().Be($$"""[{"productId":"{{mug}}","productTitle":"Mug","quantity":1}]""");
        (await ListedAsync(parcel))!.Value.GetRawText().Should()
            .Be($$"""{"id":"{{parcel}}","orderId":"{{order}}","items":[{"productId":"{{mug}}","productTitle":"Mug","quantity":1}]}""");

        (await ReceiveAsync(await Factory.GetAdminAsync(), order, parcel, (mug, 1))).StatusCode.Should().Be(HttpStatusCode.OK);

        (await StockAsync(mug)).Should().Be(4);
        (await ListedAsync(parcel)).Should().BeNull();
        await WaitUntilAsync(async () => await StatusAsync(parcel) == ReturnStatus.Refunded);
        (await AtProviderAsync(order)).Should().Contain("\"refundedAmount\":19").And.Contain("\"isRefunded\":false");
        shown = await ShownAsync(customer);
        shown.GetProperty("payment").GetProperty("status").GetString().Should().Be("COMPLETED");
        shown.GetProperty("returns")[0].GetProperty("status").GetString().Should().Be("REFUNDED");
        shown.GetProperty("returns")[0].GetProperty("amount").GetDecimal().Should().Be(19m);
    }

    [Fact]
    public async Task Receiving_Should_WorkWhileTheProviderIsDown()
    {
        var customer = await CreateCustomerAsync();
        var product = await CreateProductAsync(price: 10m, stock: 5);
        var order = await ShippedOrderAsync(customer, product, 2);
        var parcel = await RegisteredAsync(customer, order, (product, 2));
        await Factory.Payments.StopAsync();
        try
        {
            (await ReceiveAsync(await Factory.GetAdminAsync(), order, parcel, (product, 2))).StatusCode.Should().Be(HttpStatusCode.OK);
            (await StockAsync(product)).Should().Be(5);
            (await StatusAsync(parcel)).Should().Be(ReturnStatus.Refunding);
        }
        finally
        {
            await Factory.Payments.StartAsync();
        }

        await WaitUntilAsync(async () =>
        {
            // Again and again, because the job may have failed a moment ago, and would then wait for a minute.
            await Factory.QueryAsync(db => db.OrderReturns.Where(r => r.Id == parcel && r.Status == ReturnStatus.Refunding)
                .ExecuteUpdateAsync(set => set.SetProperty(r => r.NextTryOn, DateTimeOffset.UtcNow)));
            return await StatusAsync(parcel) == ReturnStatus.Refunded;
        });
        (await AtProviderAsync(order)).Should().Contain("\"refundedAmount\":20");
    }

    [Fact]
    public async Task ManyRequestsForTheLastItem_Should_RegisterOneReturn()
    {
        var customer = await CreateCustomerAsync();
        var product = await CreateProductAsync(price: 10m, stock: 5);
        var order = await ShippedOrderAsync(customer, product, 1);

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => RegisterReturnAsync(customer, order, (product, 1))));

        responses.Count(r => r.StatusCode == HttpStatusCode.OK).Should().Be(1);
        responses.Should().OnlyContain(r => (int)r.StatusCode < 500);
        (await Factory.QueryAsync(db => db.OrderReturns.CountAsync(r => r.OrderId == order))).Should().Be(1);
    }

    [Fact]
    public async Task WithdrawingAndReceivingAtOnce_Should_LetOnlyOneWin()
    {
        var admin = await Factory.GetAdminAsync();
        var customer = await CreateCustomerAsync();
        var product = await CreateProductAsync(price: 10m, stock: 50);
        var order = await ShippedOrderAsync(customer, product, 10);

        for (var i = 0; i < 10; i++)
        {
            var stock = await StockAsync(product);
            var parcel = await RegisteredAsync(customer, order, (product, 1));

            var responses = await Task.WhenAll(WithdrawAsync(customer, order, parcel), ReceiveAsync(admin, order, parcel, (product, 1)));

            responses.Count(r => r.StatusCode == HttpStatusCode.OK).Should().Be(1);
            var hasArrived = await StatusAsync(parcel) != ReturnStatus.Withdrawn;
            hasArrived.Should().Be(responses[1].StatusCode == HttpStatusCode.OK);
            (await StockAsync(product)).Should().Be(hasArrived ? stock + 1 : stock);
        }
    }

    [Fact]
    public async Task ReceivingManyTimesAtOnce_Should_ReturnTheStockOnce()
    {
        var admin = await Factory.GetAdminAsync();
        var customer = await CreateCustomerAsync();
        var product = await CreateProductAsync(price: 10m, stock: 5);
        var order = await ShippedOrderAsync(customer, product, 2);
        var parcel = await RegisteredAsync(customer, order, (product, 1));

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => ReceiveAsync(admin, order, parcel, (product, 1))));

        responses.Count(r => r.StatusCode == HttpStatusCode.OK).Should().Be(1);
        responses.Should().OnlyContain(r => (int)r.StatusCode < 500);
        (await StockAsync(product)).Should().Be(4);
    }

    [Fact]
    public async Task ReceivingTwoReturnsOfAnOrderAtOnce_Should_CountBoth()
    {
        var admin = await Factory.GetAdminAsync();
        // Two products, because changing the stock of one would already refuse one of the requests.
        Guid[] products = [await CreateProductAsync(price: 0.50m, stock: 50), await CreateProductAsync(price: 0.50m, stock: 50)];

        for (var i = 0; i < 10; i++)
        {
            // Half of the orders have the 5% off, so that $0.95 is shared by two returns. The others gave the waiting discount.
            var hasDiscount = i % 2 == 0;
            var customer = await CreateCustomerAsync();
            if (hasDiscount) await BuyAsync(customer, products[0], 1);
            var order = await OrderAsync(customer, (products[0], 1), (products[1], 1));
            await ShipAsync(order);
            int[] stock = [await StockAsync(products[0]), await StockAsync(products[1])];
            Guid[] parcels = [await RegisteredAsync(customer, order, (products[0], 1)), await RegisteredAsync(customer, order, (products[1], 1))];

            var responses = await Task.WhenAll(parcels.Zip(products, (parcel, product) => ReceiveAsync(admin, order, parcel, (product, 1))));

            // One of them can be asked to try again, because both change the order.
            responses.Should().Contain(r => r.StatusCode == HttpStatusCode.OK)
                .And.OnlyContain(r => r.StatusCode == HttpStatusCode.OK || r.StatusCode == HttpStatusCode.Conflict);
            foreach (var (parcel, product, _) in parcels.Zip(products, responses).Where(p => p.Third.StatusCode == HttpStatusCode.Conflict))
            {
                (await StatusAsync(parcel)).Should().Be(ReturnStatus.Expected);
                (await ReceiveAsync(admin, order, parcel, (product, 1))).StatusCode.Should().Be(HttpStatusCode.OK);
            }

            for (var p = 0; p < 2; p++) (await StockAsync(products[p])).Should().Be(stock[p] + 1);
            var shown = await QueryAsync(customer, "{ orders { totalPrice returns { amount } } activeDiscount { value } }");
            var returned = shown.GetProperty("orders")[0];
            returned.GetProperty("returns").EnumerateArray().Sum(r => r.GetProperty("amount").GetDecimal())
                .Should().Be(hasDiscount ? 0.95m : 1m).And.Be(returned.GetProperty("totalPrice").GetDecimal());
            shown.GetProperty("activeDiscount").ValueKind.Should().Be(hasDiscount ? JsonValueKind.Object : JsonValueKind.Null);
        }
    }

    [Fact]
    public async Task ReturningEverythingWhilePaying_Should_NotGiveTheDiscountTwice()
    {
        var admin = await Factory.GetAdminAsync();
        var product = await CreateProductAsync(price: 100m, stock: 90);

        for (var i = 0; i < 10; i++)
        {
            var customer = await CreateCustomerAsync();
            var first = await ShippedOrderAsync(customer, product, 1);
            var parcel = await RegisteredAsync(customer, first, (product, 1));
            var basket = await CreateBasketAsync(customer);
            await AddItemAsync(customer, basket, product, 1);

            // Half of the time while the payment starts, and half of the time while it is finished.
            Task<HttpResponseMessage> receiving;
            if (i % 2 == 0)
            {
                var checkout = StartPayingAsync(customer, basket);
                await Task.WhenAll(receiving = ReceiveAsync(admin, first, parcel, (product, 1)), checkout);
                await RunningPayments.PayAsync(await checkout);
                await CheckAsync(customer, PaymentIdOf(await checkout));
            }
            else
            {
                var url = await StartPayingAsync(customer, basket);
                await RunningPayments.PayAsync(url); // the provider's message races too
                await Task.WhenAll(receiving = ReceiveAsync(admin, first, parcel, (product, 1)), CheckAsync(customer, PaymentIdOf(url)));
            }

            // A discount waits exactly if a purchase without one is left. Receiving can lose, and then the first one is left.
            var isBack = (await receiving).StatusCode == HttpStatusCode.OK;
            var shown = await QueryAsync(customer, "{ orders { id usedDiscount } activeDiscount { value } }");
            shown.GetProperty("orders").GetArrayLength().Should().Be(2);
            var fullPrice = shown.GetProperty("orders").EnumerateArray()
                .Count(o => !(isBack && o.GetProperty("id").GetGuid() == first) && !o.GetProperty("usedDiscount").GetBoolean());
            (shown.GetProperty("activeDiscount").ValueKind == JsonValueKind.Null ? 0 : 1).Should().Be(fullPrice);
        }
    }

    [Fact]
    public async Task Customers_Should_NotReceiveOrClose()
    {
        var customer = await CreateCustomerAsync();
        var product = await CreateProductAsync(price: 10m, stock: 5);
        var order = await ShippedOrderAsync(customer, product, 1);
        var parcel = await RegisteredAsync(customer, order, (product, 1));

        (await ReceiveAsync(customer, order, parcel, (product, 1))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CloseAsync(customer, order, parcel)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await QueryErrorAsync(customer, "{ returnsToReceive { nodes { id } } }")).GetProperty("extensions").GetProperty("code").GetString()
            .Should().Be("NOT_ALLOWED");

        (await StatusAsync(parcel)).Should().Be(ReturnStatus.Expected);
        (await CloseAsync(await Factory.GetAdminAsync(), order, parcel)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await StatusAsync(parcel)).Should().Be(ReturnStatus.Closed);
        (await StockAsync(product)).Should().Be(4);
    }

    [Fact]
    public async Task SomeoneElsesOrder_Should_LookUnknown()
    {
        var owner = await CreateCustomerAsync();
        var product = await CreateProductAsync(price: 10m, stock: 5);
        var order = await ShippedOrderAsync(owner, product, 1);
        var parcel = await RegisteredAsync(owner, order, (product, 1));
        var other = await CreateCustomerAsync();

        await ExpectErrorAsync(await RegisterReturnAsync(other, order, (product, 1)), 404, "Order not found.");
        await ExpectErrorAsync(await WithdrawAsync(other, order, parcel), 404, "Order not found.");
        await ExpectErrorAsync(await WithdrawAsync(owner, order, Guid.NewGuid()), 404, "Return not found.");

        (await StatusAsync(parcel)).Should().Be(ReturnStatus.Expected);
    }

    [Fact]
    public async Task BadRequests_Should_BeRefused_AndNotFail()
    {
        var admin = await Factory.GetAdminAsync();
        var customer = await CreateCustomerAsync();
        var product = await CreateProductAsync(price: 10m, stock: 5);
        var order = await ShippedOrderAsync(customer, product, 2);

        foreach (var body in new[] { "{}", """{"items":null}""", """{"items":[null]}""", """{"items":[]}""", """{"items":[{"quantity":1}]}""" })
        {
            (await customer.PostAsync($"/api/Order/{order}/returns", Json(body))).StatusCode.Should().Be(HttpStatusCode.BadRequest, body);
        }

        (await RegisterReturnAsync(customer, order, (product, int.MaxValue), (product, int.MaxValue))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var parcel = await RegisteredAsync(customer, order, (product, 1), (product, 1));
        await ExpectErrorAsync(await ReceiveAsync(admin, order, parcel, (product, 1), (product, 1)), 400, "List each product only once.");
        (await ReceiveAsync(admin, order, parcel, (product, 3))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await StatusAsync(parcel)).Should().Be(ReturnStatus.Expected);

        static StringContent Json(string body) => new(body, System.Text.Encoding.UTF8, "application/json");
    }

    [Fact]
    public async Task Everyone_Should_SeeWhereToSendParcels()
    {
        (await QueryAsync(Client, "{ returnAddress }")).GetProperty("returnAddress").GetString()
            .Should().Be("Shop Returns, 1 Example Street, 12345 Example City");
    }

    [Fact]
    public async Task AReturn_Should_SendTwoEmails()
    {
        var (customer, email) = await CreateConfirmedCustomerAsync();
        var product = await CreateProductAsync(price: 10m, stock: 5, "Mug");
        var order = await ShippedOrderAsync(customer, product, 1);
        var number = order.ToString()[..8];

        var parcel = await RegisteredAsync(customer, order, (product, 1));
        await WaitUntilAsync(async () => (await ReturnEmailsAsync()).Count == 1);
        await ReceiveAsync(await Factory.GetAdminAsync(), order, parcel, (product, 1));
        await WaitUntilAsync(async () => (await ReturnEmailsAsync()).Count == 2);

        var emails = await ReturnEmailsAsync();
        emails.Should().ContainSingle(e => e.Subject == $"Your return for order {number}")
            .Which.Text.Should().Contain("1 Example Street").And.Contain("You get $10.00 back");
        emails.Should().ContainSingle(e => e.Subject == $"Your return for order {number} has arrived")
            .Which.Text.Should().Contain("$10.00 is on its way back.").And.Contain("The 5% off");

        async Task<List<ReceivedEmail>> ReturnEmailsAsync() =>
            (await Factory.ReadEmailsAsync(email)).Where(e => e.Subject.StartsWith("Your return")).ToList();
    }

    private static Task<HttpResponseMessage> RegisterReturnAsync(HttpClient client, Guid order, params (Guid Product, int Quantity)[] items) =>
        client.PostAsJsonAsync($"/api/Order/{order}/returns", new { items = items.Select(i => new { productId = i.Product, quantity = i.Quantity }) });

    private static async Task<Guid> RegisteredAsync(HttpClient client, Guid order, params (Guid Product, int Quantity)[] items)
    {
        var response = await RegisterReturnAsync(client, order, items);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<CreatedIdResponse>())!.Id;
    }

    private static Task<HttpResponseMessage> WithdrawAsync(HttpClient client, Guid order, Guid parcel) =>
        client.PostAsync($"/api/Order/{order}/returns/{parcel}/withdraw", null);

    private static Task<HttpResponseMessage> CloseAsync(HttpClient client, Guid order, Guid parcel) =>
        client.PostAsync($"/api/Order/{order}/returns/{parcel}/close", null);

    private static Task<HttpResponseMessage> ReceiveAsync(HttpClient client, Guid order, Guid parcel, params (Guid Product, int Quantity)[] sellable) =>
        client.PostAsJsonAsync($"/api/Order/{order}/returns/{parcel}/arrive",
            new { sellable = sellable.Select(i => new { productId = i.Product, quantity = i.Quantity }) });

    private static async Task<Guid> OrderAsync(HttpClient customer, params (Guid Product, int Quantity)[] items)
    {
        var basket = await CreateBasketAsync(customer);
        foreach (var (product, quantity) in items) await AddItemAsync(customer, basket, product, quantity);
        await PurchaseAsync(customer, basket);
        return (await customer.GetFromJsonAsync<List<OrderResponse>>("/api/Order"))![0].Id;
    }

    private async Task<Guid> ShippedOrderAsync(HttpClient customer, Guid product, int quantity)
    {
        var order = await OrderAsync(customer, (product, quantity));
        await ShipAsync(order);
        return order;
    }

    private async Task ShipAsync(Guid order) =>
        (await (await Factory.GetAdminAsync()).PostAsync($"/api/Order/{order}/ship", null)).StatusCode.Should().Be(HttpStatusCode.OK);

    private Task<ReturnStatus> StatusAsync(Guid parcel) =>
        Factory.QueryAsync(db => db.OrderReturns.Where(r => r.Id == parcel).Select(r => r.Status).SingleAsync());

    /// <summary>The customer's newest order.</summary>
    private static async Task<JsonElement> ShownAsync(HttpClient customer) => (await QueryAsync(customer,
        "{ orders { returnableUntil payment { status } returns { id status amount items { productId productTitle quantity } } } }"))
        .GetProperty("orders")[0];

    /// <summary>The newest returns come last, so this reads the list from its end.</summary>
    private async Task<JsonElement?> ListedAsync(Guid parcel) => (await QueryAsync(await Factory.GetAdminAsync(),
            "{ returnsToReceive(last: 50) { nodes { id orderId items { productId productTitle quantity } } } }"))
        .GetProperty("returnsToReceive").GetProperty("nodes").EnumerateArray()
        .Where(r => r.GetProperty("id").GetGuid() == parcel).Select(r => (JsonElement?)r).SingleOrDefault();

    private async Task<string> AtProviderAsync(Guid order)
    {
        var payment = await Factory.QueryAsync(db => db.Orders.Where(o => o.Id == order).Select(o => o.Payment!.Id).SingleAsync());
        using var provider = Factory.Payments.CreateClient();
        return await provider.GetStringAsync($"/payments/{payment}");
    }
}
