using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shop.Application.Contracts;
using Shop.Domain.Contracts;
using Shop.Domain.Entities;
using Shop.Domain.Enums;
using Shop.Domain.ValueObjects;
using Shop.Infrastructure.DataAccess;
using Shop.Infrastructure.Options;
using Shop.Infrastructure.Payments;
using Shop.Infrastructure.Repositories;

namespace Shop.Tests;

/// <summary>What the job does if the provider fails for one payment, or for all.</summary>
public class PaymentBackgroundServiceTests : IAsyncLifetime
{
    private readonly TestPayments _provider = new();
    private readonly ServiceProvider _services;
    private readonly PaymentBackgroundService _job;
    private readonly List<Payment> _overdue = [NewPayment(minutesOver: 3), NewPayment(minutesOver: 2)];
    private readonly List<Payment> _returning = [NewPayment(minutesOver: 1), NewPayment(minutesOver: 1)];
    private readonly List<Order> _returned = [ReturnRefundTests.NewShippedOrder(), ReturnRefundTests.NewShippedOrder()];

    public PaymentBackgroundServiceTests()
    {
        var database = Guid.NewGuid().ToString();
        _services = new ServiceCollection()
            .AddDbContext<ShopDbContext>(options => options.UseInMemoryDatabase(database))
            .AddScoped<IPaymentRepository, PaymentRepository>()
            .AddSingleton<IPaymentProvider>(_provider)
            .AddScoped<IPaymentService>(services => Purchases.CreatePayments(services.GetRequiredService<ShopDbContext>(), _provider))
            .BuildServiceProvider();
        _job = new PaymentBackgroundService(_services.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new PaymentOptions { CheckInterval = TimeSpan.FromMilliseconds(20), RetryInterval = TimeSpan.FromMinutes(1) }),
            NullLogger<PaymentBackgroundService>.Instance);
    }

    public Task InitializeAsync() => InDatabaseAsync(db =>
    {
        foreach (var payment in _returning)
        {
            payment.Refuse();
            _provider.Set(payment.Id, new ProviderPayment(ProviderPaymentState.Paid, 95m));
        }

        foreach (var order in _returned)
        {
            ReturnRefundTests.NewArrivedReturn(order);
            _provider.Set(order.Payment!.Id, new ProviderPayment(ProviderPaymentState.Paid, 38m));
        }

        db.AddRange(_overdue.Concat(_returning));
        db.AddRange(_returned);
        return db.SaveChangesAsync();
    });

    [Theory]
    [InlineData("overdue")]
    [InlineData("returning")]
    [InlineData("return")]
    public async Task OneBrokenPayment_Should_NotHoldUpTheOthers(string kind)
    {
        var broken = kind switch { "overdue" => _overdue[0], "returning" => _returning[0], _ => _returned[0].Payment! };
        _provider.Broken = broken.Id;

        await _job.StartAsync(CancellationToken.None);

        await WaitUntilAsync(async () => await StatusOfAsync(_overdue[1]) == PaymentStatus.NotPaid &&
                                         await StatusOfAsync(_returning[1]) == PaymentStatus.Returned &&
                                         await StatusOfAsync(_returned[1]) == ReturnStatus.Refunded);
        (await StatusOfAsync(broken)).Should().Be(kind switch
        {
            "overdue" => PaymentStatus.Open, "returning" => PaymentStatus.Returning, _ => PaymentStatus.Completed
        });
        (await StatusOfAsync(_returned[0])).Should().Be(kind == "return" ? ReturnStatus.Refunding : ReturnStatus.Refunded);
    }

    [Fact]
    public async Task AProviderThatIsDown_Should_BeAskedOnlyOnce_InEachRound()
    {
        _provider.IsDown = true;

        await _job.StartAsync(CancellationToken.None);

        await WaitUntilAsync(() => Task.FromResult(_provider.Requests > 0));
        await Task.Delay(300); // time for the other payments, if it went on
        _provider.Requests.Should().Be(1);
    }

    private static Payment NewPayment(int minutesOver) =>
        new(Guid.NewGuid(), Guid.NewGuid(), new Price(95m), TestAddress.Home, DateTimeOffset.UtcNow.AddMinutes(-minutesOver));

    private Task<PaymentStatus> StatusOfAsync(Payment payment) =>
        InDatabaseAsync(db => db.Payments.Where(p => p.Id == payment.Id).Select(p => p.Status).SingleAsync());

    private Task<ReturnStatus> StatusOfAsync(Order order) =>
        InDatabaseAsync(db => db.OrderReturns.Where(r => r.OrderId == order.Id).Select(r => r.Status).SingleAsync());

    private async Task<T> InDatabaseAsync<T>(Func<ShopDbContext, Task<T>> use)
    {
        await using var scope = _services.CreateAsyncScope();
        return await use(scope.ServiceProvider.GetRequiredService<ShopDbContext>());
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        for (var i = 0; i < 100; i++)
        {
            if (await condition()) return;
            await Task.Delay(50);
        }

        throw new TimeoutException("This did not happen within five seconds.");
    }

    public async Task DisposeAsync()
    {
        await _job.StopAsync(CancellationToken.None);
        await _services.DisposeAsync();
    }
}
