using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Shop.Controllers;
using Shop.Domain.Enums;

namespace Shop.Tests.Api;

/// <summary>Who can cancel an order, and what happens when several people decide about it at once.</summary>
public class CancellingTests(ShopApiFactory factory) : ApiTestBase(factory)
{
    [Fact]
    public async Task Customers_Should_CancelTheirOwnOrder()
    {
        var customer = await CreateCustomerAsync();
        var product = await CreateProductAsync(price: 10m, stock: 5);
        var order = await OrderAsync(customer, product, 2);
        (await QueryAsync(customer, "{ activeDiscount { value } }")).GetProperty("activeDiscount").ValueKind.Should().Be(JsonValueKind.Object);

        (await CancelAsync(customer, order)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await StockAsync(product)).Should().Be(5);
        (await customer.GetFromJsonAsync<OrderResponse>($"/api/Order/{order}"))!.CancelledAt
            .Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
        var shown = await QueryAsync(customer, "{ activeDiscount { value } orders { cancelledAt shippedAt usedDiscount } }");
        shown.GetProperty("activeDiscount").ValueKind.Should().Be(JsonValueKind.Null);
        shown.GetProperty("orders")[0].GetProperty("cancelledAt").ValueKind.Should().Be(JsonValueKind.String);
        shown.GetProperty("orders")[0].GetProperty("shippedAt").ValueKind.Should().Be(JsonValueKind.Null);
        shown.GetProperty("orders")[0].GetProperty("usedDiscount").GetBoolean().Should().BeFalse();
        await ExpectErrorAsync(await CancelAsync(customer, order), 400, "This order is already cancelled.");
    }

    [Fact]
    public async Task Cancelling_Should_ReturnTheMoney_AlsoAfterTheProviderWasDown()
    {
        var customer = await CreateCustomerAsync();
        var order = await OrderAsync(customer, await CreateProductAsync(price: 10m, stock: 5), 2);
        var payment = await Factory.QueryAsync(db => db.Orders.Where(o => o.Id == order).Select(o => o.Payment!.Id).SingleAsync());
        await Factory.Payments.StopAsync();
        try
        {
            (await CancelAsync(customer, order)).StatusCode.Should().Be(HttpStatusCode.OK);
            (await ShownPaymentAsync(customer)).Should().Be(("RETURNING", 20m));
        }
        finally
        {
            await Factory.Payments.StartAsync();
        }

        await Factory.QueryAsync(db => db.Payments.Where(p => p.Id == payment)
            .ExecuteUpdateAsync(set => set.SetProperty(p => p.NextTryOn, DateTimeOffset.UtcNow))); // or it waits a minute

        await WaitUntilAsync(async () => await ShownPaymentAsync(customer) == ("RETURNED", 20m));
        using var provider = Factory.Payments.CreateClient();
        (await provider.GetStringAsync($"/payments/{payment}")).Should().Contain("\"isRefunded\":true");
        // That list is for payments that never became an order, and `hasOrder` tells this one apart from them.
        (await QueryAsync(customer, $$"""{ returnedPayments { id } payment(id: "{{payment}}") { status hasOrder } }""")).GetRawText()
            .Should().Be("""{"returnedPayments":[],"payment":{"status":"RETURNED","hasOrder":true}}""");
    }

    [Fact]
    public async Task OtherCustomersAndVisitors_Should_CancelNothing()
    {
        var product = await CreateProductAsync(price: 10m, stock: 5);
        var order = await OrderAsync(await CreateCustomerAsync(), product, 1);

        await ExpectErrorAsync(await CancelAsync(await CreateCustomerAsync(), order), 404, "Order not found.");
        (await CancelAsync(Client, order)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        (await StockAsync(product)).Should().Be(4);
    }

    [Fact]
    public async Task TheAdmin_Should_CancelAnyOrder_WhichIsThenNotSent()
    {
        var admin = await Factory.GetAdminAsync();
        var order = await OrderAsync(await CreateCustomerAsync(), await CreateProductAsync(price: 10m, stock: 5), 1);
        (await IsListedAsync(admin, order)).Should().BeTrue();

        (await CancelAsync(admin, order)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await IsListedAsync(admin, order)).Should().BeFalse();
        await ExpectErrorAsync(await ShipAsync(admin, order), 400, "This order is cancelled.");
        await ExpectErrorAsync(await CancelAsync(admin, Guid.NewGuid()), 404, "Order not found.");
    }

    [Fact]
    public async Task ManyClicksAtOnce_Should_ReturnTheStockOnce_AndSendOneEmail()
    {
        var (customer, email) = (Factory.CreateClient(), NewEmail());
        await RegisterAsync(customer, email);
        await Factory.QueryAsync(db => db.Users.Where(a => a.Email == email)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.EmailConfirmed, true)));
        var product = await CreateProductAsync(price: 10m, stock: 5);
        var order = await OrderAsync(customer, product, 3);

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => CancelAsync(customer, order)));

        responses.Count(r => r.StatusCode == HttpStatusCode.OK).Should().Be(1);
        responses.Should().OnlyContain(r => (int)r.StatusCode < 500);
        (await StockAsync(product)).Should().Be(5);
        await WaitUntilAsync(async () => (await CancelledEmailsAsync(email)).Count > 0);
        await Task.Delay(3000); // another one would arrive with the next round
        (await CancelledEmailsAsync(email)).Should().ContainSingle()
            .Which.Subject.Should().Be($"Your order {order.ToString()[..8]} is cancelled");
    }

    [Fact]
    public async Task CancellingAndShippingAtOnce_Should_LetOnlyOneWin()
    {
        var admin = await Factory.GetAdminAsync();
        var customer = await CreateCustomerAsync();
        var product = await CreateProductAsync(price: 10m, stock: 50);

        for (var i = 0; i < 10; i++)
        {
            var stock = await StockAsync(product);
            var order = await OrderAsync(customer, product, 1);

            var responses = await Task.WhenAll(CancelAsync(customer, order), ShipAsync(admin, order));

            responses.Count(r => r.StatusCode == HttpStatusCode.OK).Should().Be(1);
            var saved = (await customer.GetFromJsonAsync<OrderResponse>($"/api/Order/{order}"))!;
            (saved.CancelledAt is null).Should().Be(saved.ShippedAt is not null);
            (await StockAsync(product)).Should().Be(saved.CancelledAt is null ? stock - 1 : stock);
            var payment = await Factory.QueryAsync(db => db.Orders.Where(o => o.Id == order).Select(o => o.Payment!.Status).SingleAsync());
            (payment == PaymentStatus.Completed).Should().Be(saved.CancelledAt is null);
        }
    }

    [Fact]
    public async Task CancellingDuringTheNextCheckout_Should_NotGiveTheDiscountTwice()
    {
        var customer = await CreateCustomerAsync();
        var product = await CreateProductAsync(price: 100m, stock: 90);

        for (var i = 0; i < 10; i++)
        {
            var first = await OrderAsync(customer, product, 1);
            var basket = await CreateBasketAsync(customer);
            await AddItemAsync(customer, basket, product, 1);

            // Half of the time while the payment starts, and half of the time while it is finished.
            if (i % 2 == 0)
            {
                var checkout = StartPayingAsync(customer, basket);
                await Task.WhenAll(CancelAsync(customer, first), checkout);
                await RunningPayments.PayAsync(await checkout);
                await CheckAsync(customer, PaymentIdOf(await checkout));
            }
            else
            {
                var url = await StartPayingAsync(customer, basket);
                await RunningPayments.PayAsync(url); // the provider's message races too
                await Task.WhenAll(CancelAsync(customer, first), CheckAsync(customer, PaymentIdOf(url)));
            }

            // As in the other tests with this name: a discount waits exactly if a purchase without one is left.
            var orders = (await QueryAsync(customer, "{ orders { cancelledAt usedDiscount } activeDiscount { value } }"));
            var fullPrice = orders.GetProperty("orders").EnumerateArray()
                .Count(o => o.GetProperty("cancelledAt").ValueKind == JsonValueKind.Null && !o.GetProperty("usedDiscount").GetBoolean());
            orders.GetProperty("orders").GetArrayLength().Should().Be(2);
            var waiting = orders.GetProperty("activeDiscount").ValueKind == JsonValueKind.Null ? 0 : 1;
            waiting.Should().Be(fullPrice);

            customer = await CreateCustomerAsync();
        }
    }

    private static async Task<(string?, decimal)> ShownPaymentAsync(HttpClient customer)
    {
        var payment = (await QueryAsync(customer, "{ orders { payment { status amount } } }")).GetProperty("orders")[0].GetProperty("payment");
        return (payment.GetProperty("status").GetString(), payment.GetProperty("amount").GetDecimal());
    }

    private static async Task<Guid> OrderAsync(HttpClient customer, Guid product, int quantity)
    {
        await BuyAsync(customer, product, quantity);
        return (await customer.GetFromJsonAsync<List<OrderResponse>>("/api/Order"))![0].Id;
    }

    private static Task<HttpResponseMessage> CancelAsync(HttpClient client, Guid order) =>
        client.PostAsync($"/api/Order/{order}/cancel", null);

    private static Task<HttpResponseMessage> ShipAsync(HttpClient client, Guid order) =>
        client.PostAsync($"/api/Order/{order}/ship", null);

    private async Task<List<ReceivedEmail>> CancelledEmailsAsync(string email) =>
        (await Factory.ReadEmailsAsync(email)).Where(e => e.Subject.EndsWith("is cancelled")).ToList();

    /// <summary>The newest orders come last, so this reads the list from its end.</summary>
    private static async Task<bool> IsListedAsync(HttpClient admin, Guid order) =>
        (await QueryAsync(admin, "{ ordersToShip(last: 50) { nodes { id } } }")).GetProperty("ordersToShip").GetProperty("nodes")
        .EnumerateArray().Any(o => o.GetProperty("id").GetGuid() == order);
}
