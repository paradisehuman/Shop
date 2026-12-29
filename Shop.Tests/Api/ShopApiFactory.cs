using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Shop.Controllers;
using Shop.Infrastructure.DataAccess;
using Testcontainers.MsSql;
using Testcontainers.RabbitMq;

namespace Shop.Tests.Api;

/// <summary>Starts the real app against SQL Server, RabbitMQ and an email server in containers. Needs Docker.</summary>
public class ShopApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private const string AdminEmail = "admin@example.com";
    private const string AdminPassword = "only for these tests";
    private HttpClient? _admin;

    private readonly MsSqlContainer _sqlServer =
        new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();

    private readonly RabbitMqContainer _rabbitMq =
        new RabbitMqBuilder("rabbitmq:3-management").WithUsername("guest").WithPassword("guest").Build();

    /// <summary>Accepts every email and shows it in its API.</summary>
    private readonly IContainer _mailpit = new ContainerBuilder("axllent/mailpit:v1.35")
        .WithPortBinding(1025, assignRandomHostPort: true)
        .WithPortBinding(8025, assignRandomHostPort: true)
        .WithEnvironment("MP_DISABLE_VERSION_CHECK", "true")
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(request => request.ForPort(8025).ForPath("/readyz")))
        .Build();

    /// <summary>The payment provider. Its messages reach this app without a network.</summary>
    public RunningPayments Payments { get; }

    /// <summary>False lets the provider's messages fail, so that a test decides who finishes a payment.</summary>
    public bool ArePaymentMessagesArriving { get; set; } = true;

    public ShopApiFactory() => Payments = new RunningPayments(new PaymentMessages(this));

    public Task InitializeAsync() =>
        Task.WhenAll(_sqlServer.StartAsync(), _rabbitMq.StartAsync(), _mailpit.StartAsync(), Payments.StartAsync());

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // The container's own connection string uses the master database. EF Core creates this one, with the same settings
        // as the shop's real database.
        var database = new SqlConnectionStringBuilder(_sqlServer.GetConnectionString()) { InitialCatalog = "ShopDb" };
        builder.UseSetting("ConnectionStrings:DefaultConnection", database.ConnectionString);
        builder.UseSetting("Database:MigrateOnStartup", "true");
        builder.UseSetting("BasketReservation:CheckInterval", "00:00:01");
        builder.UseSetting("Cleanup:Interval", "00:00:01");
        // All tests share one address, so they would soon reach the real limits. In a container, nginx tells the address.
        builder.UseSetting("RequestLimits:SignInsPerMinute", "100000");
        builder.UseSetting("RequestLimits:RequestsPerMinute", "100000");
        builder.UseSetting("ForwardedHeaders_Enabled", "true");
        builder.UseSetting("Admin:Email", AdminEmail);
        builder.UseSetting("Admin:Password", AdminPassword);
        builder.UseSetting("Email:Host", _mailpit.Hostname);
        builder.UseSetting("Email:Port", _mailpit.GetMappedPublicPort(1025).ToString());
        builder.UseSetting("Payment:Url", Payments.Address);
        builder.UseSetting("Payment:Key", RunningPayments.Key);
        builder.UseSetting("Payment:CheckInterval", "00:00:01");
        builder.UseSetting("Payment:RetryInterval", "00:00:01");
        builder.UseSetting("RabbitMqOptions:Host", _rabbitMq.Hostname);
        builder.UseSetting("RabbitMqOptions:Port", _rabbitMq.GetMappedPublicPort(5672).ToString());
    }

    /// <summary>The emails that arrived for this address, the newest first.</summary>
    public async Task<List<ReceivedEmail>> ReadEmailsAsync(string to)
    {
        using var mailpit = new HttpClient { BaseAddress = new Uri($"http://{_mailpit.Hostname}:{_mailpit.GetMappedPublicPort(8025)}") };
        var found = await mailpit.GetFromJsonAsync<JsonElement>($"/api/v1/search?query={Uri.EscapeDataString($"to:\"{to}\"")}");

        var emails = new List<ReceivedEmail>();
        foreach (var email in found.GetProperty("messages").EnumerateArray())
        {
            var all = await mailpit.GetFromJsonAsync<JsonElement>($"/api/v1/message/{email.GetProperty("ID").GetString()}");
            emails.Add(new ReceivedEmail(all.GetProperty("From").GetProperty("Address").GetString()!,
                all.GetProperty("Subject").GetString()!, all.GetProperty("Text").GetString()!.ReplaceLineEndings("\n").Trim()));
        }

        return emails;
    }

    /// <summary>The admin that the app creates at startup, signed in once for all tests.</summary>
    public async Task<HttpClient> GetAdminAsync()
    {
        if (_admin is not null) return _admin;

        var admin = CreateClient();
        (await admin.PostAsJsonAsync("/api/Account/login", new LoginRequest(AdminEmail, AdminPassword))).EnsureSuccessStatusCode();
        return _admin = admin;
    }

    public async Task<T> QueryAsync<T>(Func<ShopDbContext, Task<T>> query)
    {
        await using var scope = Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<ShopDbContext>());
    }

    /// <summary>How many apps take events from the queue at the moment.</summary>
    public async Task<int> CountConsumersAsync() =>
        (await _rabbitMq.ExecAsync(["rabbitmqctl", "list_consumers", "-q", "--no-table-headers", "queue_name"]))
        .Stdout.Split('\n').Count(line => line == "shop-events");

    async Task IAsyncLifetime.DisposeAsync()
    {
        await Payments.DisposeAsync();
        await base.DisposeAsync();
        await _rabbitMq.DisposeAsync();
        await _mailpit.DisposeAsync();
        await _sqlServer.DisposeAsync();
    }

    private class PaymentMessages(ShopApiFactory shop) : HttpMessageHandler
    {
        private readonly Lazy<HttpMessageInvoker> _shop = new(() => new HttpMessageInvoker(shop.Server.CreateHandler()));

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            shop.ArePaymentMessagesArriving
                ? _shop.Value.SendAsync(request, cancellationToken)
                : Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
    }
}

public record ReceivedEmail(string From, string Subject, string Text);
