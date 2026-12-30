using System.Net;
using System.Net.Sockets;
using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shop.Domain.Contracts;
using Shop.Domain.Exceptions;
using Shop.Infrastructure.Options;
using Shop.Infrastructure.Payments;

namespace Shop.Tests;

/// <summary>The shop's side of the connection, against the real fake provider.</summary>
public class PaymentProviderTests : IAsyncLifetime
{
    private readonly RunningPayments _payments = new();
    private PaymentProvider _provider = null!;
    private readonly Guid _id = Guid.NewGuid();

    [Fact]
    public async Task APayment_Should_BeStartedReadPaidAndRefunded()
    {
        var url = await StartAsync();
        url.Should().Be($"{_payments.Address}/pay/{_id}");
        (await _provider.GetAsync(_id)).Should().Be(new ProviderPayment(ProviderPaymentState.Open, 18.91m));

        var back = await RunningPayments.ClickAsync(url, "pay");

        back.Headers.Location.Should().Be($"http://shop.test/payment/{_id}");
        (await _provider.GetAsync(_id))!.State.Should().Be(ProviderPaymentState.Paid);
        (await _provider.CloseAsync(_id))!.State.Should().Be(ProviderPaymentState.Paid);
        for (var i = 0; i < 2; i++) await _provider.RefundAsync(_id);
        using var client = _payments.CreateClient();
        (await client.GetStringAsync($"/payments/{_id}")).Should().Contain("\"isRefunded\":true");
    }

    [Fact]
    public async Task PartOfAPayment_Should_BeRefundedOnce()
    {
        await RunningPayments.PayAsync(await StartAsync());
        var refund = Guid.NewGuid();

        for (var i = 0; i < 2; i++) await _provider.RefundPartAsync(_id, refund, 9.45m);

        using var client = _payments.CreateClient();
        (await client.GetStringAsync($"/payments/{_id}")).Should().Contain("\"isRefunded\":false").And.Contain("\"refundedAmount\":9.45");
    }

    [Fact]
    public async Task MoreThanWasPaid_Should_NotBeRefundable()
    {
        await RunningPayments.PayAsync(await StartAsync());

        await _provider.Awaiting(p => p.RefundPartAsync(_id, Guid.NewGuid(), 18.92m)).Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task StartingAgain_Should_GiveTheSamePage()
    {
        (await StartAsync()).Should().Be(await StartAsync());
    }

    [Fact]
    public async Task Closing_Should_EndAnOpenPayment()
    {
        await StartAsync();

        (await _provider.CloseAsync(_id))!.State.Should().Be(ProviderPaymentState.Closed);

        (await _provider.GetAsync(_id))!.State.Should().Be(ProviderPaymentState.Closed);
    }

    [Fact]
    public async Task AnUnknownPayment_Should_BeNull_AndNotRefundable()
    {
        (await _provider.GetAsync(_id)).Should().BeNull();
        (await _provider.CloseAsync(_id)).Should().BeNull();
        await _provider.Awaiting(p => p.RefundAsync(_id)).Should().ThrowAsync<InvalidOperationException>();
        await _provider.Awaiting(p => p.RefundPartAsync(_id, Guid.NewGuid(), 1m)).Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task AnUnpaidPayment_Should_NotBeRefundable()
    {
        await StartAsync();

        await _provider.Awaiting(p => p.RefundAsync(_id)).Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task AStoppedProvider_Should_BeUnavailable()
    {
        await StartAsync();
        (await _provider.AnswersAsync(CancellationToken.None)).Should().BeTrue();

        await _payments.StopAsync();

        await ExpectUnavailableAsync(_provider);
        (await _provider.AnswersAsync(CancellationToken.None)).Should().BeFalse();
    }

    [Fact]
    public async Task AWrongKey_Should_BeUnavailable()
    {
        var provider = Create(_payments.Address, "wrong");

        await ExpectUnavailableAsync(provider);
        (await provider.AnswersAsync(CancellationToken.None)).Should().BeFalse(); // for the health check
    }

    [Fact]
    public async Task AProviderThatHangs_Should_BeUnavailable()
    {
        using var silent = new TcpListener(IPAddress.Loopback, 0); // takes the connection and never answers
        silent.Start();
        var provider = Create($"http://{silent.LocalEndpoint}", RunningPayments.Key, timeout: TimeSpan.FromMilliseconds(300));

        await provider.Awaiting(p => p.GetAsync(_id)).Should().ThrowAsync<PaymentUnavailableException>();
    }

    private async Task ExpectUnavailableAsync(PaymentProvider provider)
    {
        foreach (var request in new Func<Task>[]
                 {
                     () => provider.StartAsync(_id, 10m, DateTimeOffset.UtcNow.AddMinutes(15)), () => provider.GetAsync(_id),
                     () => provider.CloseAsync(_id), () => provider.RefundAsync(_id),
                     () => provider.RefundPartAsync(_id, Guid.NewGuid(), 1m)
                 })
        {
            await request.Should().ThrowAsync<PaymentUnavailableException>();
        }
    }

    private Task<string> StartAsync() => _provider.StartAsync(_id, 18.91m, DateTimeOffset.UtcNow.AddMinutes(15));

    private static PaymentProvider Create(string url, string key, TimeSpan? timeout = null)
    {
        var options = new PaymentOptions { Url = url, Key = key, NotifyUrl = "http://api.test" };
        var client = new HttpClient();
        PaymentProvider.Configure(client, options);
        client.Timeout.Should().Be(TimeSpan.FromSeconds(5));
        if (timeout is not null) client.Timeout = timeout.Value;
        return new PaymentProvider(client, Options.Create(options), Options.Create(new EmailOptions { ShopUrl = "http://shop.test/" }),
            NullLogger<PaymentProvider>.Instance);
    }

    public async Task InitializeAsync()
    {
        await _payments.StartAsync();
        _provider = Create(_payments.Address, RunningPayments.Key);
    }

    public async Task DisposeAsync() => await _payments.DisposeAsync();
}
