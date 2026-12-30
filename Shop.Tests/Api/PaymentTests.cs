using System.Net;
using System.Net.Http.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shop.Application.Contracts;
using Shop.Application.Services;
using Shop.Controllers;
using Shop.Domain.Contracts;
using Shop.Domain.Entities;
using Shop.Domain.Enums;
using Shop.Domain.Exceptions;
using Shop.Domain.ValueObjects;

namespace Shop.Tests.Api;

/// <summary>Paying with the real provider app, and what happens when things arrive at the same moment.</summary>
public class PaymentTests(ShopApiFactory factory) : ApiTestBase(factory), IDisposable
{
    [Fact]
    public async Task ClosingTheBrowser_Should_StillCreateTheOrder()
    {
        var customer = await CreateCustomerAsync();
        var basket = await FillBasketAsync(customer);

        await RunningPayments.PayAsync(await StartPayingAsync(customer, basket));

        await WaitUntilAsync(async () => await CountOrdersAsync(customer) == 1);
        (await StateAsync(basket)).Should().Be((PaymentStatus.Completed, BasketStatus.Completed));
    }

    [Fact]
    public async Task Leaving_Should_BuyNothing()
    {
        var customer = await CreateCustomerAsync();
        var basket = await FillBasketAsync(customer);
        var url = await StartPayingAsync(customer, basket);

        await RunningPayments.ClickAsync(url, "decline");
        (await CheckAsync(customer, PaymentIdOf(url))).Should().Be("open");
        await RunningPayments.ClickAsync(url, "leave");

        (await CheckAsync(customer, PaymentIdOf(url))).Should().Be("notPaid");
        (await StateAsync(basket)).Should().Be((PaymentStatus.NotPaid, BasketStatus.Active));
        (await CountOrdersAsync(customer)).Should().Be(0);
        await PurchaseAsync(customer, basket);
    }

    [Fact]
    public async Task MessageReturnAndJob_AtOnce_Should_CreateOneOrder()
    {
        Factory.ArePaymentMessagesArriving = false;
        var customer = await CreateCustomerAsync();
        await BuyAsync(customer, await CreateProductAsync(price: 10m, stock: 1), 1); // for a discount
        var basket = await FillBasketAsync(customer);
        var url = await StartPayingAsync(customer, basket);
        var id = PaymentIdOf(url);
        await RunningPayments.PayAsync(url);

        await Task.WhenAll(Enumerable.Range(0, 10).SelectMany(_ => new[]
        {
            Task.Run(async () => (await CheckAsync(customer, id)).Should().Be("completed")),
            Task.Run(async () => (await NotifyAsync(id)).StatusCode.Should().Be(HttpStatusCode.NoContent)),
            Task.Run(async () =>
            {
                await using var scope = Factory.Services.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IPaymentService>().SettleOverdueAsync(id);
            })
        }));

        (await CountOrdersAsync(customer)).Should().Be(2);
        (await StateAsync(basket)).Should().Be((PaymentStatus.Completed, BasketStatus.Completed));
        var customerId = await CustomerIdAsync(basket);
        (await Factory.QueryAsync(db => db.Discounts.Where(d => d.CustomerId == customerId).Select(d => d.Status).ToListAsync()))
            .Should().BeEquivalentTo([DiscountStatus.Used, DiscountStatus.Active]);
    }

    [Fact]
    public async Task StoppingAndPaying_AtOnce_Should_NeverGiveBothOrNeither()
    {
        var customer = await CreateCustomerAsync();
        var orders = 0;
        for (var i = 0; i < 20; i++)
        {
            var basket = await FillBasketAsync(customer);
            var url = await StartPayingAsync(customer, basket);

            var pay = RunningPayments.ClickAsync(url, "pay");
            var stop = customer.PostAsync($"/api/Payment/{PaymentIdOf(url)}/stop", null);
            var wasPaid = (await pay).StatusCode == HttpStatusCode.SeeOther;
            (await stop).StatusCode.Should().Be(HttpStatusCode.OK);

            if (wasPaid) orders++;
            (await StateAsync(basket)).Should().Be(wasPaid
                ? (PaymentStatus.Completed, BasketStatus.Completed)
                : (PaymentStatus.NotPaid, BasketStatus.Active));
            (await CountOrdersAsync(customer)).Should().Be(orders);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CheckingOutTwice_AtOnce_Should_StartOnePayment(bool sameBasket)
    {
        for (var round = 0; round < 5; round++)
        {
            var customer = await CreateCustomerAsync();
            var product = await CreateProductAsync(price: 10m, stock: 90);
            var baskets = new List<Guid>();
            for (var i = 0; i < 6; i++) baskets.Add(sameBasket && i > 0 ? baskets[0] : await FillBasketAsync(customer, product));

            var answers = await Task.WhenAll(baskets.Select(b => CheckoutAsync(customer, b)));

            answers.Should().Contain(a => a.StatusCode == HttpStatusCode.OK);
            foreach (var refused in answers.Where(a => a.StatusCode != HttpStatusCode.OK))
            {
                if (sameBasket) refused.StatusCode.Should().Be(HttpStatusCode.Conflict);
                else await ExpectErrorAsync(refused, 400, "You're already paying for another basket.");
            }

            var customerId = await CustomerIdAsync(baskets[0]);
            (await Factory.QueryAsync(db => db.Payments.CountAsync(p => p.CustomerId == customerId))).Should().Be(1);
            (await Factory.QueryAsync(db => db.Baskets.CountAsync(b => b.CustomerId == customerId && b.Status == BasketStatus.Paying)))
                .Should().Be(1);
            var urls = await Task.WhenAll(answers.Where(a => a.StatusCode == HttpStatusCode.OK)
                .Select(async a => (await a.Content.ReadFromJsonAsync<CheckoutResponse>())!.PaymentUrl));
            urls.Distinct().Should().ContainSingle();
        }
    }

    [Fact]
    public async Task ProviderDown_Should_BuyNothing()
    {
        var customer = await CreateCustomerAsync();
        var product = await CreateProductAsync(price: 10m, stock: 5);
        var basket = await FillBasketAsync(customer, product);
        await Factory.Payments.StopAsync();
        try
        {
            await ExpectErrorAsync(await CheckoutAsync(customer, basket), 503, "Payment is not available right now. Nothing was bought.");
        }
        finally
        {
            await Factory.Payments.StartAsync();
        }

        (await StateAsync(basket)).Should().Be((PaymentStatus.NotPaid, BasketStatus.Active));
        (await ChangeQuantityAsync(customer, basket, product, 2)).StatusCode.Should().Be(HttpStatusCode.OK);
        await PurchaseAsync(customer, basket, expectedTotal: 20m);
    }

    /// <summary>
    /// The first request saves the payment, and gets no answer from the provider. Before it can give the payment up, the
    /// customer continues it in another tab.
    /// </summary>
    [Fact]
    public async Task ContinuingInAnotherTab_Should_KeepTheBasketLocked_When_TheFirstCallFails()
    {
        var customer = await CreateCustomerAsync();
        var basket = await FillBasketAsync(customer);
        var customerId = await CustomerIdAsync(basket);
        string? otherTab = null;

        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var provider = new FailingAfter(async () => otherTab = await StartPayingAsync(customer, basket));
            var checkout = ActivatorUtilities.CreateInstance<CheckoutService>(scope.ServiceProvider, provider);
            await checkout.Awaiting(c => c.CheckoutAsync(basket, customerId, TestAddress.Home)).Should()
                .ThrowAsync<PaymentUnavailableException>().WithMessage("Payment is not available right now. Please try again.");
        }

        (await StateAsync(basket)).Should().Be((PaymentStatus.Open, BasketStatus.Paying));
        await RunningPayments.PayAsync(otherTab!);
        (await CheckAsync(customer, PaymentIdOf(otherTab!))).Should().Be("completed");
    }

    [Fact]
    public async Task PayingAfterTheShopGaveUp_Should_ReturnTheMoney()
    {
        var customer = await CreateCustomerAsync();
        var basket = await FillBasketAsync(customer);
        var url = await StartPayingAsync(customer, basket);
        await Factory.QueryAsync(async db =>
        {
            await db.Payments.Where(p => p.BasketId == basket)
                .ExecuteUpdateAsync(set => set.SetProperty(p => p.Status, PaymentStatus.NotPaid));
            return await db.Baskets.Where(b => b.Id == basket)
                .ExecuteUpdateAsync(set => set.SetProperty(b => b.Status, BasketStatus.Active));
        });

        await RunningPayments.PayAsync(url);

        await WaitUntilAsync(async () => (await StateAsync(basket)).Payment == PaymentStatus.Returned);
        (await StateAsync(basket)).Basket.Should().Be(BasketStatus.Active);
        (await CountOrdersAsync(customer)).Should().Be(0);
    }

    [Fact]
    public async Task MadeUpMessage_Should_ChangeNothing()
    {
        var customer = await CreateCustomerAsync();
        var basket = await FillBasketAsync(customer);
        var id = PaymentIdOf(await StartPayingAsync(customer, basket));

        foreach (var payment in new[] { id, Guid.NewGuid() })
        {
            (await NotifyAsync(payment)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        (await StateAsync(basket)).Should().Be((PaymentStatus.Open, BasketStatus.Paying));
        (await CountOrdersAsync(customer)).Should().Be(0);
    }

    [Fact]
    public async Task SomeoneElsesPayment_Should_LookUnknown()
    {
        var owner = await CreateCustomerAsync();
        var basket = await FillBasketAsync(owner);
        var id = PaymentIdOf(await StartPayingAsync(owner, basket));
        var other = await CreateCustomerAsync();

        foreach (var action in new[] { "check", "stop" })
        {
            await ExpectErrorAsync(await other.PostAsync($"/api/Payment/{id}/{action}", null), 404, "Payment not found.");
            (await Client.PostAsync($"/api/Payment/{id}/{action}", null)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        (await StateAsync(basket)).Should().Be((PaymentStatus.Open, BasketStatus.Paying));
    }

    [Fact]
    public async Task AnAbandonedPayment_Should_UnlockTheBasket_WhenItsTimeIsOver()
    {
        await using var shop = Factory.WithWebHostBuilder(builder => builder.UseSetting("Payment:TimeLimit", "00:00:02"));
        var customer = shop.CreateClient();
        await RegisterAsync(customer, NewEmail());
        var basket = await FillBasketAsync(customer);
        var url = await StartPayingAsync(customer, basket);

        await WaitUntilAsync(async () => await StateAsync(basket) == (PaymentStatus.NotPaid, BasketStatus.Active));

        (await RunningPayments.ClickAsync(url, "pay")).StatusCode.Should().Be(HttpStatusCode.OK); // still on the page
        (await CountOrdersAsync(customer)).Should().Be(0);
    }

    /// <summary>The clocks of the shop and the provider can differ.</summary>
    [Fact]
    public async Task AnOverduePayment_Should_BeClosedAtTheProviderToo()
    {
        var customer = await CreateCustomerAsync();
        var basket = await FillBasketAsync(customer);
        var url = await StartPayingAsync(customer, basket);

        await EndTimeAsync(basket);

        await WaitUntilAsync(async () => await StateAsync(basket) == (PaymentStatus.NotPaid, BasketStatus.Active));
        (await RunningPayments.ClickAsync(url, "pay")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await CheckAsync(customer, PaymentIdOf(url))).Should().Be("notPaid");
    }

    [Fact]
    public async Task ProviderDownWhenTheTimeIsOver_Should_KeepTheBasketLocked_UntilItAnswers()
    {
        Factory.ArePaymentMessagesArriving = false;
        var customer = await CreateCustomerAsync();
        var product = await CreateProductAsync(price: 10m, stock: 5);
        var basket = await FillBasketAsync(customer, product);
        await RunningPayments.PayAsync(await StartPayingAsync(customer, basket));
        await Factory.Payments.StopAsync();
        try
        {
            await EndTimeAsync(basket);
            await Task.Delay(TimeSpan.FromSeconds(3)); // the job runs every second here

            (await StateAsync(basket)).Should().Be((PaymentStatus.Open, BasketStatus.Paying));
            await ExpectErrorAsync(await ChangeQuantityAsync(customer, basket, product, 2), 400,
                "You're paying for this basket. Finish or stop paying before you change it.");
        }
        finally
        {
            await Factory.Payments.StartAsync();
        }

        await WaitUntilAsync(async () => await StateAsync(basket) == (PaymentStatus.Completed, BasketStatus.Completed));
        (await CountOrdersAsync(customer)).Should().Be(1);
    }

    /// <summary>One payment that the provider has never heard of must not hold up the other.</summary>
    [Fact]
    public async Task Money_Should_GoBack_AfterTheProviderWasDown()
    {
        Factory.ArePaymentMessagesArriving = false;
        var customer = await CreateCustomerAsync();
        var (basket, unknown) = (await FillBasketAsync(customer), await FillBasketAsync(await CreateCustomerAsync()));
        var id = PaymentIdOf(await PayAsync(customer, basket));
        var strange = new Payment(Guid.NewGuid(), unknown, new Price(10m), TestAddress.Home, DateTimeOffset.UtcNow);
        strange.Refuse();
        strange.ClearDomainEvents();
        await Factory.Payments.StopAsync();
        try
        {
            await Factory.QueryAsync(db => db.Payments.Where(p => p.Id == id).ExecuteUpdateAsync(set => set
                .SetProperty(p => p.Status, PaymentStatus.Returning)
                .SetProperty(p => p.ReturningSince, DateTimeOffset.UtcNow)
                .SetProperty(p => p.NextTryOn, DateTimeOffset.UtcNow)));
            await WaitUntilAsync(async () => await NextTryAsync(id) > DateTimeOffset.UtcNow.AddSeconds(30));
            (await StateAsync(basket)).Payment.Should().Be(PaymentStatus.Returning);
        }
        finally
        {
            await Factory.Payments.StartAsync();
        }

        await Factory.QueryAsync(async db =>
        {
            db.Payments.Add(strange); // the older one, so it comes first
            await db.SaveChangesAsync();
            return await db.Payments.Where(p => p.Id == id)
                .ExecuteUpdateAsync(set => set.SetProperty(p => p.NextTryOn, DateTimeOffset.UtcNow));
        });

        await WaitUntilAsync(async () => (await StateAsync(basket)).Payment == PaymentStatus.Returned);
        using var provider = Factory.Payments.CreateClient();
        (await provider.GetStringAsync($"/payments/{id}")).Should().Contain("\"isRefunded\":true");
        (await StateAsync(unknown)).Payment.Should().Be(PaymentStatus.Returning);
        (await NextTryAsync(strange.Id)).Should().BeAfter(DateTimeOffset.UtcNow.AddSeconds(30));
        await Factory.QueryAsync(db => db.Payments.Where(p => p.Id == strange.Id).ExecuteDeleteAsync()); // or the health gets worse
    }

    private static async Task<string> PayAsync(HttpClient customer, Guid basket)
    {
        var url = await StartPayingAsync(customer, basket);
        await RunningPayments.PayAsync(url);
        return url;
    }

    private Task EndTimeAsync(Guid basket) => Factory.QueryAsync(db => db.Payments.Where(p => p.BasketId == basket)
        .ExecuteUpdateAsync(set => set.SetProperty(p => p.EndsAt, DateTimeOffset.UtcNow.AddSeconds(-1))));

    private Task<DateTimeOffset?> NextTryAsync(Guid payment) =>
        Factory.QueryAsync(db => db.Payments.Where(p => p.Id == payment).Select(p => p.NextTryOn).SingleAsync());

    private Task<HttpResponseMessage> NotifyAsync(Guid payment) => Client.PostAsync($"/api/Payment/{payment}/notify", null);

    private async Task<Guid> FillBasketAsync(HttpClient customer, Guid? product = null)
    {
        var basket = await CreateBasketAsync(customer);
        var item = product ?? await CreateProductAsync(price: 10m, stock: 5);
        (await AddItemAsync(customer, basket, item, 1)).EnsureSuccessStatusCode();
        return basket;
    }

    private static async Task<int> CountOrdersAsync(HttpClient customer) =>
        (await customer.GetFromJsonAsync<List<OrderResponse>>("/api/Order"))!.Count;

    private Task<Guid> CustomerIdAsync(Guid basket) =>
        Factory.QueryAsync(db => db.Baskets.Where(b => b.Id == basket).Select(b => b.CustomerId).SingleAsync());

    private Task<(PaymentStatus Payment, BasketStatus Basket)> StateAsync(Guid basket) => Factory.QueryAsync(async db =>
        (await db.Payments.Where(p => p.BasketId == basket).Select(p => p.Status).SingleAsync(),
            await db.Baskets.Where(b => b.Id == basket).Select(b => b.Status).SingleAsync()));

    public void Dispose() => Factory.ArePaymentMessagesArriving = true;

    /// <summary>A provider that doesn't answer, but only after something else has happened.</summary>
    private class FailingAfter(Func<Task> first) : IPaymentProvider
    {
        public TimeSpan TimeLimit => TimeSpan.FromMinutes(15);

        public async Task<string> StartAsync(Guid id, decimal amount, DateTimeOffset endsAt)
        {
            await first();
            throw new PaymentUnavailableException();
        }

        public Task<ProviderPayment?> GetAsync(Guid id) => throw new NotSupportedException();
        public Task<ProviderPayment?> CloseAsync(Guid id) => throw new NotSupportedException();
        public Task RefundAsync(Guid id) => throw new NotSupportedException();
        public Task RefundPartAsync(Guid id, Guid refundId, decimal amount) => throw new NotSupportedException();
        public Task<bool> AnswersAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
