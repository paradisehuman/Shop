using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Shop.Application.Services;
using Shop.Domain.Contracts;
using Shop.Domain.Entities;
using Shop.Domain.Enums;
using Shop.Domain.Events.Payment;
using Shop.Domain.Exceptions;
using Shop.Domain.ValueObjects;
using Shop.Infrastructure.DataAccess;
using Shop.Infrastructure.Repositories;

namespace Shop.Tests;

/// <summary>
/// Checking out and finishing payments with the real services on EF Core's in-memory provider. What happens at the same
/// moment is tested in Api/PaymentTests, because it needs a real database.
/// </summary>
public class PayingTests
{
    private readonly ShopDbContext _db;
    private readonly Conflicts _conflicts = new();
    private readonly TestPayments _provider = new();
    private readonly BasketService _baskets;
    private readonly CheckoutService _checkout;
    private readonly PaymentService _payments;
    private readonly Product _lamp = new("picture", "Lamp", "Description", new Price(100m), new Stock(10));
    private readonly Guid _customer;

    public PayingTests()
    {
        _db = new ShopDbContext(new DbContextOptionsBuilder<ShopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .AddInterceptors(_conflicts)
            .Options);
        _baskets = new BasketService(new BasketRepository(_db), new ProductService(new ProductRepository(_db)), new CustomerRepository(_db));
        _checkout = Purchases.CreateCheckout(_db, _provider);
        _payments = Purchases.CreatePayments(_db, _provider);

        var customer = new Customer("Test");
        _db.AddRange(customer, _lamp);
        _db.SaveChanges();
        _customer = customer.Id;
    }

    [Fact]
    public async Task CheckingOut_Should_LockTheBasket_InOneSave_AndOrderNothingYet()
    {
        await EarnDiscountAsync();
        var basket = await CreateBasketAsync(2);
        var saves = CountSaves();

        var url = await _checkout.CheckoutAsync(basket, _customer, TestAddress.Home, expectedTotal: 190m);

        saves().Should().Be(1);
        var payment = await PaymentAsync(basket);
        url.Should().Be($"http://payments.test/pay/{payment.Id}");
        payment.Status.Should().Be(PaymentStatus.Open);
        payment.CustomerId.Should().Be(_customer);
        payment.Amount.Value.Should().Be(190m);
        payment.Address.Should().BeEquivalentTo(TestAddress.Home);
        payment.EndsAt.Should().BeCloseTo(DateTimeOffset.UtcNow.AddMinutes(15), TimeSpan.FromSeconds(10));
        (await _provider.GetAsync(payment.Id)).Should().Be(new ProviderPayment(ProviderPaymentState.Open, 190m));
        await ExpectAsync(basket, PaymentStatus.Open, BasketStatus.Paying, orders: 0);
        (await ActiveDiscountsAsync()).Should().Be(1);
    }

    [Theory]
    [InlineData(false, 200)]
    [InlineData(true, 190)]
    public async Task Paying_Should_CreateTheOrder_InOneSave(bool hasDiscount, int total)
    {
        if (hasDiscount) await EarnDiscountAsync();
        var basket = await CreateBasketAsync(2);
        var id = await CheckOutAsync(basket);
        _provider.Pay(id);
        var saves = CountSaves();

        var payment = await _payments.CheckAsync(id, _customer);

        saves().Should().Be(1);
        payment.Status.Should().Be(PaymentStatus.Completed);
        await ExpectAsync(basket, PaymentStatus.Completed, BasketStatus.Completed, orders: 1);
        (await PaymentAsync(basket)).Address.Should().BeNull();
        var order = await _db.Orders.AsNoTracking().Include(o => o.Payment).SingleAsync(o => o.Payment!.Id == id);
        order.TotalPrice.Value.Should().Be(total);
        order.UsedDiscount.Should().Be(hasDiscount);
        order.Address.Should().BeEquivalentTo(TestAddress.Home);
        (await _db.Discounts.CountAsync(d => d.Status == DiscountStatus.Used)).Should().Be(hasDiscount ? 1 : 0);
        (await ActiveDiscountsAsync()).Should().Be(1);
    }

    /// <summary>"unknown" means that the provider doesn't know the payment.</summary>
    [Theory]
    [InlineData("check", "paid", PaymentStatus.Completed)]
    [InlineData("check", "closed", PaymentStatus.NotPaid)]
    [InlineData("check", "unknown", PaymentStatus.Open)]
    [InlineData("check", "open", PaymentStatus.Open)]
    [InlineData("message", "paid", PaymentStatus.Completed)]
    [InlineData("message", "closed", PaymentStatus.NotPaid)]
    [InlineData("message", "unknown", PaymentStatus.Open)]
    [InlineData("message", "open", PaymentStatus.Open)]
    [InlineData("stop", "paid", PaymentStatus.Completed)]
    [InlineData("stop", "closed", PaymentStatus.NotPaid)]
    [InlineData("stop", "unknown", PaymentStatus.NotPaid)]
    [InlineData("stop", "open", PaymentStatus.NotPaid)]
    [InlineData("overdue", "paid", PaymentStatus.Completed)]
    [InlineData("overdue", "closed", PaymentStatus.NotPaid)]
    [InlineData("overdue", "unknown", PaymentStatus.NotPaid)]
    [InlineData("overdue", "open", PaymentStatus.NotPaid)]
    public async Task AnOpenPayment_Should_FollowTheProvider(string way, string state, PaymentStatus expected)
    {
        await EarnDiscountAsync();
        var basket = await CreateBasketAsync(2);
        var id = await CheckOutAsync(basket);
        if (state == "paid") _provider.Pay(id);
        if (state == "closed") await _provider.CloseAsync(id);
        if (state == "unknown") _provider.Forget(id);

        await SettleAsync(way, id);

        var (status, orders) = expected switch
        {
            PaymentStatus.Completed => (BasketStatus.Completed, 1),
            PaymentStatus.NotPaid => (BasketStatus.Active, 0),
            _ => (BasketStatus.Paying, 0)
        };
        await ExpectAsync(basket, expected, status, orders);
        (await ActiveDiscountsAsync()).Should().Be(1);
        (await StockAsync()).Should().Be(7); // one for the discount
        if (way is "stop" or "overdue") (await _provider.GetAsync(id))?.State.Should().NotBe(ProviderPaymentState.Open);
    }

    [Theory]
    [InlineData("check")]
    [InlineData("message")]
    [InlineData("stop")]
    [InlineData("overdue")]
    public async Task PaidAfterTheShopGaveUp_Should_ReturnTheMoney(string way)
    {
        var basket = await CreateBasketAsync(2);
        var id = await CheckOutAsync(basket);
        _provider.Forget(id);
        await _payments.StopAsync(id, _customer);
        _provider.Set(id, new ProviderPayment(ProviderPaymentState.Paid, 200m));

        await SettleAsync(way, id);

        await ExpectAsync(basket, PaymentStatus.Returning, BasketStatus.Active, orders: 0);
    }

    [Theory]
    [InlineData("another amount")]
    [InlineData("no basket")]
    public async Task PaidButImpossibleToOrder_Should_ReturnTheMoney(string problem)
    {
        var basket = await CreateBasketAsync(2);
        var id = await CheckOutAsync(basket);
        _provider.Set(id, new ProviderPayment(ProviderPaymentState.Paid, problem == "another amount" ? 1m : 200m));
        if (problem == "no basket")
        {
            _db.Remove(await _db.Baskets.Include(b => b.Items).SingleAsync(b => b.Id == basket));
            await _db.SaveChangesAsync();
        }

        var payment = await _payments.CheckAsync(id, _customer);

        payment.Status.Should().Be(PaymentStatus.Returning);
        _db.ChangeTracker.Clear();
        (await PaymentAsync(basket)).Should().BeEquivalentTo(new { Status = PaymentStatus.Returning, Address = (Address?)null });
        (await _db.Orders.AnyAsync()).Should().BeFalse();
        (await ActiveDiscountsAsync()).Should().Be(0);
        (await _db.OutboxMessages.ToListAsync()).Select(m => m.ReadEvent()).OfType<PaymentRefusedEvent>()
            .Should().ContainSingle().Which.PaymentId.Should().Be(id);
        if (problem == "another amount") (await _db.Baskets.SingleAsync()).Status.Should().Be(BasketStatus.Active);
    }

    [Theory]
    [InlineData("paid")]
    [InlineData("returning")]
    public async Task AFinishedPayment_Should_StayAsItIs_WithoutAskingTheProvider(string end)
    {
        var basket = await CreateBasketAsync(2);
        var id = await CheckOutAsync(basket);
        _provider.Set(id, new ProviderPayment(ProviderPaymentState.Paid, end == "paid" ? 200m : 1m));
        var finished = (await _payments.CheckAsync(id, _customer)).Status;
        var requests = _provider.Requests;
        _provider.IsDown = true;

        foreach (var way in new[] { "check", "message", "stop", "overdue" }) await SettleAsync(way, id);

        _provider.Requests.Should().Be(requests);
        (await PaymentAsync(basket)).Status.Should().Be(finished);
        (await _db.Orders.CountAsync()).Should().Be(end == "paid" ? 1 : 0);
    }

    [Fact]
    public async Task WithoutAnAnswer_Should_NothingChange()
    {
        var basket = await CreateBasketAsync(2);
        var id = await CheckOutAsync(basket);
        _provider.Pay(id);
        _provider.IsDown = true;

        (await _payments.CheckAsync(id, _customer)).Status.Should().Be(PaymentStatus.Open);
        await _payments.Awaiting(p => p.HandleMessageAsync(id)).Should().ThrowAsync<PaymentUnavailableException>();
        await _payments.Awaiting(p => p.SettleOverdueAsync(id)).Should().ThrowAsync<PaymentUnavailableException>();
        await _payments.Awaiting(p => p.StopAsync(id, _customer)).Should().ThrowAsync<PaymentUnavailableException>()
            .WithMessage("Payment is not available right now. Your basket stays as it is until we know whether you paid.");

        await ExpectAsync(basket, PaymentStatus.Open, BasketStatus.Paying, orders: 0);
    }

    [Fact]
    public async Task ProviderDownAtCheckout_Should_BuyNothing_AndUnlockTheBasket()
    {
        await EarnDiscountAsync();
        var basket = await CreateBasketAsync(2);
        _provider.IsDown = true;

        await _checkout.Awaiting(c => c.CheckoutAsync(basket, _customer, TestAddress.Home)).Should()
            .ThrowAsync<PaymentUnavailableException>().WithMessage("Payment is not available right now. Nothing was bought.");

        await ExpectAsync(basket, PaymentStatus.NotPaid, BasketStatus.Active, orders: 0);
        (await ActiveDiscountsAsync()).Should().Be(1);
        await _baskets.ChangeQuantityAsync(basket, _customer, _lamp.Id, 1);
        _provider.IsDown = false;
        (await _checkout.CheckoutAsync(basket, _customer, TestAddress.Home, expectedTotal: 95m)).Should().NotBeNull();
    }

    [Fact]
    public async Task CheckingOutAgain_Should_ContinueTheSamePayment_WithTheNewAddress()
    {
        var basket = await CreateBasketAsync(2);
        var url = await _checkout.CheckoutAsync(basket, _customer, TestAddress.Home);

        var again = await _checkout.CheckoutAsync(basket, _customer, Office, expectedTotal: 200m);

        again.Should().Be(url);
        _db.ChangeTracker.Clear();
        (await _db.Payments.SingleAsync()).Address.Should().BeEquivalentTo(Office);
        (await StockAsync()).Should().Be(8);
    }

    [Fact]
    public async Task ContinuingWithoutAnAnswer_Should_KeepThePaymentOpen_AndTheNewAddress()
    {
        var basket = await CreateBasketAsync(2);
        await CheckOutAsync(basket);
        _provider.IsDown = true;

        await _checkout.Awaiting(c => c.CheckoutAsync(basket, _customer, Office)).Should()
            .ThrowAsync<PaymentUnavailableException>().WithMessage("Payment is not available right now. Please try again.");

        await ExpectAsync(basket, PaymentStatus.Open, BasketStatus.Paying, orders: 0);
        (await PaymentAsync(basket)).Address.Should().BeEquivalentTo(Office); // saved before the provider was asked
    }

    [Fact]
    public async Task ContinuingWithAnotherTotal_Should_ChangeNothing()
    {
        var basket = await CreateBasketAsync(2);
        await CheckOutAsync(basket);

        await _checkout.Awaiting(c => c.CheckoutAsync(basket, _customer, Office, expectedTotal: 100m)).Should()
            .ThrowAsync<BusinessRuleException>()
            .WithMessage("The total has changed. Nothing was bought. Check the new total and try again.");

        _db.ChangeTracker.Clear();
        (await PaymentAsync(basket)).Address.Should().BeEquivalentTo(TestAddress.Home);
    }

    [Fact]
    public async Task CheckingOutAfterTheTimeIsOver_Should_StartANewPayment()
    {
        var basket = await CreateBasketAsync(2);
        _provider.TimeLimit = TimeSpan.FromMinutes(-1);
        var old = await CheckOutAsync(basket);
        _provider.TimeLimit = TimeSpan.FromMinutes(15);

        var url = await _checkout.CheckoutAsync(basket, _customer, TestAddress.Home);

        url.Should().NotContain(old.ToString());
        _db.ChangeTracker.Clear();
        (await _db.Payments.SingleAsync(p => p.Id == old)).Status.Should().Be(PaymentStatus.NotPaid);
        (await _db.Payments.CountAsync(p => p.Status == PaymentStatus.Open)).Should().Be(1);
        (await _db.Baskets.SingleAsync()).Status.Should().Be(BasketStatus.Paying);
    }

    [Fact]
    public async Task CheckingOutAfterTheTimeIsOver_Should_NotBuyTwice_When_ItWasPaid()
    {
        var basket = await CreateBasketAsync(2);
        _provider.TimeLimit = TimeSpan.FromMinutes(-1);
        _provider.Pay(await CheckOutAsync(basket));

        await _checkout.Awaiting(c => c.CheckoutAsync(basket, _customer, TestAddress.Home)).Should()
            .ThrowAsync<BusinessRuleException>().WithMessage("Cannot check out an empty or completed basket.");

        await ExpectAsync(basket, PaymentStatus.Completed, BasketStatus.Completed, orders: 1);
    }

    [Fact]
    public async Task AnotherBasket_Should_WaitForTheOpenPayment()
    {
        var first = await CreateBasketAsync(2);
        await CheckOutAsync(first);
        var second = await CreateBasketAsync(1);

        await _checkout.Awaiting(c => c.CheckoutAsync(second, _customer, TestAddress.Home)).Should()
            .ThrowAsync<BusinessRuleException>().WithMessage("You're already paying for another basket.");

        await ExpectAsync(first, PaymentStatus.Open, BasketStatus.Paying, orders: 0);
        _db.ChangeTracker.Clear();
        (await _db.Baskets.SingleAsync(b => b.Id == second)).Status.Should().Be(BasketStatus.Active);
    }

    [Fact]
    public async Task AFreeOrder_Should_NeedNoPayment()
    {
        _lamp.Update(_lamp.Picture, _lamp.Title, _lamp.Description, new Price(0m));
        await _db.SaveChangesAsync();
        var basket = await CreateBasketAsync(2);
        var saves = CountSaves();

        (await _checkout.CheckoutAsync(basket, _customer, TestAddress.Home, expectedTotal: 0m)).Should().BeNull();

        saves().Should().Be(1);
        _provider.Requests.Should().Be(0);
        _db.ChangeTracker.Clear();
        (await _db.Payments.AnyAsync()).Should().BeFalse();
        var order = await _db.Orders.Include(o => o.Payment).SingleAsync();
        order.Payment.Should().BeNull();
        order.Address.Should().BeEquivalentTo(TestAddress.Home);
        (await _db.Baskets.SingleAsync()).Status.Should().Be(BasketStatus.Completed);
        (await ActiveDiscountsAsync()).Should().Be(1);
    }

    [Fact]
    public async Task ReleasedItems_Should_BeReservedForThePayment()
    {
        var basket = await CreateBasketAsync(4);
        await _baskets.ReleaseInactiveBasketAsync(basket, DateTimeOffset.UtcNow.AddMinutes(1));

        var id = await CheckOutAsync(basket);
        (await StockAsync()).Should().Be(6);
        await _baskets.ReleaseInactiveBasketAsync(basket, DateTimeOffset.UtcNow.AddMinutes(1));

        (await StockAsync()).Should().Be(6);
        _provider.Pay(id);
        (await _payments.CheckAsync(id, _customer)).Status.Should().Be(PaymentStatus.Completed);
    }

    [Fact]
    public async Task SomeoneElsesPayment_Should_LookUnknown()
    {
        var id = await CheckOutAsync(await CreateBasketAsync(1));

        foreach (var (payment, customer) in new[] { (id, Guid.NewGuid()), (Guid.NewGuid(), _customer) })
        {
            await _payments.Awaiting(p => p.CheckAsync(payment, customer)).Should().ThrowAsync<NotFoundException>()
                .WithMessage("Payment not found.");
            await _payments.Awaiting(p => p.StopAsync(payment, customer)).Should().ThrowAsync<NotFoundException>()
                .WithMessage("Payment not found.");
        }

        await _payments.HandleMessageAsync(Guid.NewGuid()); // has no reader who could learn anything
    }

    [Fact]
    public async Task ABasketThatIsBeingPaid_Should_BeTheOpenOne()
    {
        var paying = await CreateBasketAsync(1);
        await CheckOutAsync(paying);
        await CreateBasketAsync(1); // newer

        _baskets.GetOpenBasket(_customer)!.Id.Should().Be(paying);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Conflicts_Should_BeTriedAgain_ThreeTimesInAll(int conflicts)
    {
        var basket = await CreateBasketAsync(2);
        var id = await CheckOutAsync(basket);
        _provider.Pay(id);
        _conflicts.Left = conflicts;

        var act = () => _payments.CheckAsync(id, _customer);

        if (conflicts == 2) (await act()).Status.Should().Be(PaymentStatus.Completed);
        else await act.Should().ThrowAsync<DbUpdateConcurrencyException>();
        _db.ChangeTracker.Clear();
        (await _db.Orders.CountAsync()).Should().Be(conflicts == 2 ? 1 : 0);
        (await PaymentAsync(basket)).Status.Should().Be(conflicts == 2 ? PaymentStatus.Completed : PaymentStatus.Open);
    }

    [Fact]
    public async Task ReturningMoney_Should_TryAgainLater_UntilTheProviderConfirms()
    {
        var id = await RefuseAsync();
        _provider.IsDown = true;

        await _payments.Awaiting(p => p.ReturnMoneyAsync(id)).Should().ThrowAsync<PaymentUnavailableException>();

        var waiting = await _db.Payments.AsNoTracking().SingleAsync();
        waiting.Status.Should().Be(PaymentStatus.Returning);
        waiting.NextTryOn.Should().BeCloseTo(DateTimeOffset.UtcNow.AddMinutes(1), TimeSpan.FromSeconds(10));
        _provider.IsDown = false;
        await _payments.ReturnMoneyAsync(id); // too early
        (await _db.Payments.AsNoTracking().SingleAsync()).Status.Should().Be(PaymentStatus.Returning);
        await SetNextTryAsync(id, DateTimeOffset.UtcNow);

        await _payments.ReturnMoneyAsync(id);

        (await _db.Payments.AsNoTracking().SingleAsync()).Status.Should().Be(PaymentStatus.Returned);
    }

    [Fact]
    public async Task MoneyThatTheProviderDoesNotReturn_Should_StayOnItsWay()
    {
        var id = await RefuseAsync();
        _provider.Forget(id);

        await _payments.Awaiting(p => p.ReturnMoneyAsync(id)).Should().ThrowAsync<InvalidOperationException>();

        _db.ChangeTracker.Clear();
        (await _db.Payments.SingleAsync()).Should().Match<Payment>(p =>
            p.Status == PaymentStatus.Returning && p.NextTryOn > DateTimeOffset.UtcNow.AddSeconds(50));
    }

    [Fact]
    public async Task AnOrder_Should_KeepItsMoney()
    {
        var id = await CheckOutAsync(await CreateBasketAsync(1));
        _provider.Pay(id);
        await _payments.CheckAsync(id, _customer);
        var requests = _provider.Requests;

        await _payments.ReturnMoneyAsync(id);

        _provider.Requests.Should().Be(requests);
        (await _db.Payments.AsNoTracking().SingleAsync()).Status.Should().Be(PaymentStatus.Completed);
    }

    /// <summary>
    /// The provider may still get the request for the page after the shop has given up. If its message about the payment gets
    /// lost too, only asking again can find the money.
    /// </summary>
    [Theory]
    [InlineData("stopped")]
    [InlineData("down")]
    public async Task APaymentThatEndedWithoutAnAnswer_Should_BeAskedAboutAgain_WhenItsTimeIsOver(string way)
    {
        var id = await EndWithoutAnAnswerAsync(way);
        var repository = new PaymentRepository(_db);
        (await repository.GetOverdueIdsAsync(DateTimeOffset.UtcNow)).Should().BeEmpty();
        (await repository.GetOverdueIdsAsync(DateTimeOffset.UtcNow.AddMinutes(16))).Should().Equal(id);

        _provider.Set(id, new ProviderPayment(ProviderPaymentState.Paid, 100m));
        await _payments.SettleOverdueAsync(id);

        (await _db.Payments.AsNoTracking().SingleAsync()).Status.Should().Be(PaymentStatus.Returning);
    }

    [Theory]
    [InlineData(ProviderPaymentState.Open)] // by the provider's clock
    [InlineData(ProviderPaymentState.Closed)]
    [InlineData(null)]
    public async Task APaymentThatNobodyPaid_Should_BeAskedAboutOnlyOnceMore(ProviderPaymentState? state)
    {
        var id = await EndWithoutAnAnswerAsync("stopped");
        if (state is not null) _provider.Set(id, new ProviderPayment(state.Value, 100m));
        await _payments.StopAsync(id, _customer); // too early to be sure
        (await PaymentsToAskAboutAsync()).Should().Equal(id);
        await SetNextTryAsync(id, DateTimeOffset.UtcNow);

        await _payments.SettleOverdueAsync(id);

        (await PaymentsToAskAboutAsync()).Should().BeEmpty();
        (await _db.Payments.AsNoTracking().SingleAsync()).Status.Should().Be(PaymentStatus.NotPaid);
        if (state is not null) (await _provider.GetAsync(id))!.State.Should().Be(ProviderPaymentState.Closed);
    }

    [Fact]
    public async Task APaymentThatTheProviderClosed_Should_NotBeAskedAboutAgain()
    {
        var id = await CheckOutAsync(await CreateBasketAsync(1));

        await _payments.StopAsync(id, _customer);

        (await PaymentsToAskAboutAsync()).Should().BeEmpty();
    }

    private Task<List<Guid>> PaymentsToAskAboutAsync() => new PaymentRepository(_db).GetOverdueIdsAsync(DateTimeOffset.UtcNow.AddMinutes(16));

    private async Task<Guid> EndWithoutAnAnswerAsync(string way)
    {
        var basket = await CreateBasketAsync(1);
        if (way == "down")
        {
            _provider.IsDown = true;
            await this.Awaiting(_ => CheckOutAsync(basket)).Should().ThrowAsync<PaymentUnavailableException>();
            _provider.IsDown = false;
        }
        else
        {
            var id = await CheckOutAsync(basket);
            _provider.Forget(id);
            await _payments.StopAsync(id, _customer);
        }

        return (await _db.Payments.AsNoTracking().SingleAsync(p => p.Status == PaymentStatus.NotPaid)).Id;
    }

    private async Task<Guid> RefuseAsync()
    {
        var id = await CheckOutAsync(await CreateBasketAsync(1));
        _provider.Set(id, new ProviderPayment(ProviderPaymentState.Paid, 1m));
        (await _payments.CheckAsync(id, _customer)).Status.Should().Be(PaymentStatus.Returning);
        return id;
    }

    private async Task SetNextTryAsync(Guid id, DateTimeOffset time)
    {
        _db.Entry((await _db.Payments.FindAsync(id))!).Property(p => p.NextTryOn).CurrentValue = time;
        await _db.SaveChangesAsync();
    }

    private static Address Office => new("Omar", "1 Hill Street", "K2B 1C2", "Ottawa", "Canada");

    private async Task SettleAsync(string way, Guid id)
    {
        switch (way)
        {
            case "check": await _payments.CheckAsync(id, _customer); break;
            case "stop": await _payments.StopAsync(id, _customer); break;
            case "message": await _payments.HandleMessageAsync(id); break;
            case "overdue": await _payments.SettleOverdueAsync(id); break;
        }
    }

    private async Task<Guid> CreateBasketAsync(int lamps)
    {
        var basket = await _baskets.CreateBasketAsync(_customer);
        await _baskets.AddItemToBasketAsync(basket, _customer, _lamp.Id, lamps);
        return basket;
    }

    private async Task<Guid> CheckOutAsync(Guid basket)
    {
        await _checkout.CheckoutAsync(basket, _customer, TestAddress.Home);
        return (await _db.Payments.AsNoTracking().SingleAsync(p => p.BasketId == basket && p.Status == PaymentStatus.Open)).Id;
    }

    /// <summary>Buys one lamp. The order is deleted again, so that tests can count their own.</summary>
    private async Task EarnDiscountAsync()
    {
        await Purchases.BuyAsync(_db, await CreateBasketAsync(1), _customer);
        _db.RemoveRange(await _db.Orders.Include(o => o.Items).ToListAsync());
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        (await ActiveDiscountsAsync()).Should().Be(1);
    }

    private async Task ExpectAsync(Guid basket, PaymentStatus payment, BasketStatus status, int orders)
    {
        _db.ChangeTracker.Clear();
        (await PaymentAsync(basket)).Status.Should().Be(payment);
        (await _db.Baskets.SingleAsync(b => b.Id == basket)).Status.Should().Be(status);
        (await _db.Orders.CountAsync()).Should().Be(orders);
    }

    private Task<Payment> PaymentAsync(Guid basket) => _db.Payments.AsNoTracking().SingleAsync(p => p.BasketId == basket);

    private Task<int> ActiveDiscountsAsync() => _db.Discounts.CountAsync(d => d.Status == DiscountStatus.Active);

    private Task<int> StockAsync() => _db.Products.AsNoTracking().Select(p => p.Stock.Quantity).SingleAsync();

    private Func<int> CountSaves()
    {
        var saves = 0;
        _db.SavedChanges += (_, _) => saves++;
        return () => saves;
    }

    /// <summary>Lets the next saves fail as if another request had been faster. The in-memory provider has no row versions.</summary>
    private class Conflicts : SaveChangesInterceptor
    {
        public int Left { get; set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            Left-- > 0 ? throw new DbUpdateConcurrencyException() : ValueTask.FromResult(result);
    }
}
