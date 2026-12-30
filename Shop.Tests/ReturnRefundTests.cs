using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Shop.Domain.Contracts;
using Shop.Domain.Entities;
using Shop.Domain.Enums;
using Shop.Domain.Exceptions;
using Shop.Domain.ValueObjects;
using Shop.Infrastructure.DataAccess;
using Shop.Infrastructure.Repositories;

namespace Shop.Tests;

/// <summary>The money of a return that has arrived. The background job calls this, and its own tests are elsewhere.</summary>
public class ReturnRefundTests
{
    private readonly TestPayments _provider = new();
    private readonly ShopDbContext _db = new(new DbContextOptionsBuilder<ShopDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .Options);

    [Fact]
    public async Task TheRefund_Should_UseTheIdOfTheReturn()
    {
        var order = await AddOrderAsync(NewArrivedReturn);

        await RefundAsync(order.Returns[0].Id);

        _provider.Refunds.Should().ContainSingle().Which.Should().Be(KeyValuePair.Create(order.Returns[0].Id, (order.Payment!.Id, 19m)));
        (await _db.OrderReturns.SingleAsync()).Should().BeEquivalentTo(new { Status = ReturnStatus.Refunded, NextTryOn = (DateTimeOffset?)null });
        (await _db.Payments.SingleAsync()).Status.Should().Be(PaymentStatus.Completed);
    }

    [Fact]
    public async Task TwoReturnsOfOnePayment_Should_BothBeRefunded()
    {
        var order = await AddOrderAsync(o =>
        {
            NewArrivedReturn(o);
            NewArrivedReturn(o);
        });

        var ids = await new PaymentRepository(_db).GetReturnIdsToRefundAsync(DateTimeOffset.UtcNow);
        ids.Should().BeEquivalentTo(order.Returns.Select(r => r.Id));
        foreach (var id in ids) await RefundAsync(id);

        _provider.Refunds.Values.Should().Equal((order.Payment!.Id, 19m), (order.Payment.Id, 19m));
        (await _db.OrderReturns.AllAsync(r => r.Status == ReturnStatus.Refunded)).Should().BeTrue();
    }

    [Fact]
    public async Task ARefundWhoseAnswerWasNotSaved_Should_UseTheSameIdAgain()
    {
        var id = (await AddOrderAsync(NewArrivedReturn)).Returns[0].Id;
        await RefundAsync(id);
        var saved = _db.Entry(await _db.OrderReturns.SingleAsync());
        saved.Property(r => r.Status).CurrentValue = ReturnStatus.Refunding;
        saved.Property(r => r.NextTryOn).CurrentValue = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync();

        await RefundAsync(id);

        _provider.Requests.Should().Be(2);
        _provider.Refunds.Keys.Should().Equal(id); // with one ID, the provider pays once
        (await _db.OrderReturns.SingleAsync()).Status.Should().Be(ReturnStatus.Refunded);
    }

    [Fact]
    public async Task AProviderThatIsDown_Should_BeAskedLater()
    {
        var id = (await AddOrderAsync(NewArrivedReturn)).Returns[0].Id;
        _provider.IsDown = true;

        await Purchases.CreatePayments(_db, _provider).Awaiting(p => p.RefundReturnAsync(id)).Should().ThrowAsync<PaymentUnavailableException>();

        _db.ChangeTracker.Clear();
        var saved = await _db.OrderReturns.SingleAsync();
        saved.Status.Should().Be(ReturnStatus.Refunding);
        saved.NextTryOn.Should().BeCloseTo(DateTimeOffset.UtcNow.AddMinutes(1), TimeSpan.FromSeconds(10));
        (await new PaymentRepository(_db).GetReturnIdsToRefundAsync(DateTimeOffset.UtcNow)).Should().BeEmpty();

        _provider.IsDown = false;
        await RefundAsync(id); // too early
        _provider.Refunds.Should().BeEmpty();
    }

    [Fact]
    public async Task AReturnThatHasNotArrived_Should_NotBeRefunded()
    {
        var order = await AddOrderAsync(o => o.RegisterReturn([(o.Items[0].ProductId, 1)], DateTimeOffset.UtcNow));

        (await new PaymentRepository(_db).GetReturnIdsToRefundAsync(DateTimeOffset.UtcNow)).Should().BeEmpty();
        await RefundAsync(order.Returns[0].Id);
        await RefundAsync(Guid.NewGuid());

        _provider.Requests.Should().Be(0);
    }

    /// <summary>One of the two mugs, which cost $20 with 5% off.</summary>
    internal static void NewArrivedReturn(Order order)
    {
        var parcel = order.RegisterReturn([(order.Items[0].ProductId, 1)], DateTimeOffset.UtcNow);
        order.ReceiveReturn(parcel.Id, new Dictionary<Guid, int>(), DateTimeOffset.UtcNow);
    }

    /// <summary>Two mugs for $38, paid and shipped.</summary>
    internal static Order NewShippedOrder()
    {
        var basket = new Basket(Guid.NewGuid());
        basket.AddItem(new Product(Guid.NewGuid(), "picture", "Mug", "Description", new Price(20m), new Stock(5)), 2).Reserve();
        var payment = new Payment(basket.CustomerId, basket.Id, new Price(38m), TestAddress.Home, DateTimeOffset.UtcNow);
        payment.Complete();
        var order = new Order(basket.CustomerId, basket.Items, new Price(38m), TestAddress.Home, payment: payment);
        order.Ship();
        return order;
    }

    private async Task<Order> AddOrderAsync(Action<Order> prepare)
    {
        var order = NewShippedOrder();
        prepare(order);
        _provider.Set(order.Payment!.Id, new ProviderPayment(ProviderPaymentState.Paid, 38m));
        _db.Add(order);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        return order;
    }

    private async Task RefundAsync(Guid id)
    {
        await Purchases.CreatePayments(_db, _provider).RefundReturnAsync(id);
        _db.ChangeTracker.Clear();
    }
}
