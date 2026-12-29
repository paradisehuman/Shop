using System.Diagnostics;
using System.Net;
using AwesomeAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Shop.Infrastructure;

namespace Shop.Tests.Api;

/// <summary>What the shop does while something it needs is down.</summary>
public class RecoveryTests(ShopApiFactory factory) : ApiTestBase(factory)
{
    [Fact]
    public async Task Health_Should_BeReadable_WithoutASignIn()
    {
        var response = await Client.GetAsync("/health");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should()
            .Be("""{"status":"Healthy","checks":{"database":"Healthy","events":"Healthy","email":"Healthy","payment":"Healthy"}}""");
    }

    [Fact]
    public async Task Health_Should_Return503_When_TheDatabaseIsDown()
    {
        await using var shop = Factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:DefaultConnection", "Server=localhost,1;Database=ShopDb;User Id=SA;Password=unused")
            .UseSetting("Database:MigrateOnStartup", "false")
            .UseSetting("Admin:Email", "")
            .UseSetting("Admin:Password", "")
            .UseSetting("RabbitMqOptions:Port", "1"));

        var response = await shop.CreateClient().GetAsync("/health").WaitAsync(TimeSpan.FromSeconds(10));

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await response.Content.ReadAsStringAsync()).Should()
            .Be("""{"status":"Unhealthy","checks":{"database":"Unhealthy","events":"Unhealthy","email":"Unhealthy","payment":"Degraded"}}""");
    }

    [Fact]
    public async Task Health_Should_StayGood_When_ThePaymentProviderIsDown()
    {
        await Factory.Payments.StopAsync();
        try
        {
            var response = await Client.GetAsync("/health");

            response.StatusCode.Should().Be(HttpStatusCode.OK); // a restart would not help
            (await response.Content.ReadAsStringAsync()).Should().Contain("\"status\":\"Degraded\"").And.Contain("\"payment\":\"Degraded\"");
        }
        finally
        {
            await Factory.Payments.StartAsync();
        }
    }

    [Fact]
    public async Task Shop_Should_OpenAndSell_When_RabbitMqIsDown()
    {
        var product = await CreateProductAsync(price: 10m, stock: 5);
        var shop = Factory.WithWebHostBuilder(builder => builder.UseSetting("RabbitMqOptions:Port", "1")); // nobody listens there

        var customer = await Task.Run(shop.CreateClient).WaitAsync(TimeSpan.FromSeconds(20));
        (await RegisterAsync(customer, NewEmail())).StatusCode.Should().Be(HttpStatusCode.OK);
        await BuyAsync(customer, product, quantity: 2);

        (await StockAsync(product)).Should().Be(3);
        var stopping = Stopwatch.StartNew();
        await shop.DisposeAsync();
        stopping.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task StoppingWhileConnecting_Should_LeaveNoConnection()
    {
        var bus = Factory.Services.GetRequiredService<EventBus>();
        await bus.Connected;
        var consumers = await Factory.CountConsumersAsync();

        // Connecting takes about 30 ms, so most of these stop in the middle of it.
        for (var wait = 0; wait < 20; wait += 2)
        {
            var other = ActivatorUtilities.CreateInstance<EventBus>(Factory.Services);
            await other.StartAsync(CancellationToken.None);
            await Task.Delay(wait);
            await other.StopAsync(CancellationToken.None);
        }

        await Task.Delay(TimeSpan.FromSeconds(2)); // the connections still have to be made before they can be closed
        (await Factory.CountConsumersAsync()).Should().Be(consumers);
    }
}
