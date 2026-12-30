using System.Diagnostics;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Shop.Domain.Entities;
using Shop.Domain.ValueObjects;
using Shop.Infrastructure.DataAccess;
using Shop.Infrastructure.Health;

namespace Shop.Tests;

public class PaymentHealthCheckTests
{
    private readonly TestPayments _provider = new();
    private readonly ShopDbContext _db = new(new DbContextOptionsBuilder<ShopDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .Options);

    [Theory]
    [InlineData(null, HealthStatus.Healthy)]
    [InlineData(4, HealthStatus.Healthy)]
    [InlineData(6, HealthStatus.Degraded)]
    public async Task MoneyThatWaitsToGoBack_Should_BeDegraded(int? minutes, HealthStatus expected)
    {
        if (minutes is not null)
        {
            var payment = new Payment(Guid.NewGuid(), Guid.NewGuid(), new Price(95m), TestAddress.Home, DateTimeOffset.UtcNow);
            payment.Refuse();
            payment.TryReturnLater(DateTimeOffset.UtcNow.AddMinutes(10)); // waiting for its next try doesn't make it better
            _db.Add(payment).Property(p => p.ReturningSince).CurrentValue = DateTimeOffset.UtcNow.AddMinutes(-minutes.Value);
            await _db.SaveChangesAsync();
        }

        (await CheckAsync()).Status.Should().Be(expected);
    }

    [Theory]
    [InlineData(true, 4, HealthStatus.Healthy)]
    [InlineData(true, 6, HealthStatus.Degraded)]
    [InlineData(false, 4, HealthStatus.Healthy)]
    [InlineData(false, 6, HealthStatus.Degraded)]
    public async Task APaymentWhoseEndNobodyKnows_Should_BeDegraded(bool isOpen, int minutes, HealthStatus expected)
    {
        var payment = new Payment(Guid.NewGuid(), Guid.NewGuid(), new Price(95m), TestAddress.Home, DateTimeOffset.UtcNow.AddMinutes(-minutes));
        if (!isOpen) payment.EndUnpaid(isCertain: false);
        _db.Add(payment);
        await _db.SaveChangesAsync();

        (await CheckAsync()).Status.Should().Be(expected);
    }

    [Theory]
    [InlineData(4, HealthStatus.Healthy)]
    [InlineData(6, HealthStatus.Degraded)]
    public async Task ARefundThatWaits_Should_BeDegraded(int minutes, HealthStatus expected)
    {
        var order = ReturnRefundTests.NewShippedOrder();
        ReturnRefundTests.NewArrivedReturn(order);
        order.Returns[0].TryRefundLater(DateTimeOffset.UtcNow.AddMinutes(10));
        _db.Add(order);
        _db.Entry(order.Returns[0]).Property(r => r.ArrivedAt).CurrentValue = DateTimeOffset.UtcNow.AddMinutes(-minutes);
        await _db.SaveChangesAsync();

        (await CheckAsync()).Status.Should().Be(expected);
    }

    [Fact]
    public async Task AProviderThatIsDown_Should_BeDegraded()
    {
        _provider.IsDown = true;

        (await CheckAsync()).Status.Should().Be(HealthStatus.Degraded);
    }

    [Fact]
    public async Task AProviderThatHangs_Should_BeDegraded_AfterTwoSeconds()
    {
        _provider.IsHanging = true;
        var watch = Stopwatch.StartNew();

        (await CheckAsync()).Status.Should().Be(HealthStatus.Degraded);

        watch.Elapsed.Should().BeCloseTo(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(0.9)); // the whole check has three
    }

    private Task<HealthCheckResult> CheckAsync() => new PaymentHealthCheck(_db, _provider).CheckHealthAsync(new HealthCheckContext());
}
