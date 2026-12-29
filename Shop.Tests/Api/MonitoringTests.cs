using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using Shop.Controllers;

namespace Shop.Tests.Api;

/// <summary>What the API reports. These tests collect it in memory. The address it would normally go to does not answer.</summary>
public class MonitoringTests : ApiTestBase, IAsyncLifetime
{
    private readonly Collected<Activity> _traces = new();
    private readonly Collected<LogRecord> _logs = new();
    private readonly List<Metric> _metrics = [];
    private readonly WebApplicationFactory<Program> _shop;

    public MonitoringTests(ShopApiFactory factory) : base(factory) =>
        _shop = factory.WithWebHostBuilder(builder => builder
            .UseSetting("OTEL_EXPORTER_OTLP_ENDPOINT", "http://localhost:1")
            .ConfigureTestServices(services => services
                .ConfigureOpenTelemetryTracerProvider(t => t.AddProcessor(new SimpleActivityExportProcessor(_traces)))
                .ConfigureOpenTelemetryLoggerProvider(l => l.AddProcessor(new SimpleLogRecordExportProcessor(_logs)))
                .ConfigureOpenTelemetryMeterProvider(m => m.AddInMemoryExporter(_metrics))));

    [Fact]
    public async Task Queries_Should_BeNamed_AndShowTheirSql()
    {
        await QueryAsync(_shop.CreateClient(), "query Products { products { nodes { id } } }");

        var request = await FindAsync(a => a.Kind == ActivityKind.Server);
        request.DisplayName.Should().Contain("Products");
        _traces.Items.Should().Contain(a => a.TraceId == request.TraceId && IsSql(a));
    }

    [Fact]
    public async Task Events_Should_HaveOneTrace_FromSendingToConsuming()
    {
        (await RegisterAsync(_shop.CreateClient(), NewEmail())).StatusCode.Should().Be(HttpStatusCode.OK);

        var sent = await FindAsync(a => a.Kind == ActivityKind.Producer && a.DisplayName.Contains("CustomerCreatedEvent"));
        var received = await FindAsync(a => a.Kind == ActivityKind.Consumer && a.TraceId == sent.TraceId);
        await FindAsync(a => IsSql(a) && a.TraceId == received.TraceId);
    }

    [Fact]
    public async Task HealthChecksAndBackgroundJobs_Should_LeaveNoTraces()
    {
        var visitor = _shop.CreateClient();
        // Events of earlier tests may still be on their way.
        await WaitUntilAsync(async () => await Factory.QueryAsync(db => Task.FromResult(!db.OutboxMessages.Any())));
        await Task.Delay(TimeSpan.FromSeconds(1));
        _traces.Items.Clear();

        (await visitor.GetAsync("/health")).StatusCode.Should().Be(HttpStatusCode.OK);
        await Task.Delay(TimeSpan.FromSeconds(3)); // every job runs once a second here

        // The payment provider runs inside this process, so its requests show up here too. In the stacks they don't.
        _traces.Items.Select(a => a.DisplayName).Where(name => !name.Contains(" /payments/")).Should().BeEmpty();
    }

    [Fact]
    public async Task Visitors_Should_NotBeAbleToHideARequest()
    {
        var visitor = _shop.CreateClient();
        visitor.DefaultRequestHeaders.Add("traceparent", "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-00"); // the last 00 asks for no trace

        await QueryAsync(visitor, "query Hidden { products { nodes { id } } }");

        await FindAsync(a => a.Kind == ActivityKind.Server && a.DisplayName.Contains("Hidden"));
    }

    [Fact]
    public async Task Nothing_Should_ContainPersonalData()
    {
        const string address = "203.0.113.9";
        var customer = _shop.CreateClient();
        customer.DefaultRequestHeaders.Add("X-Forwarded-For", address); // as nginx does
        var email = NewEmail();
        const string password = "a very secret password";
        await RegisterAsync(customer, email, password);
        await LoginAsync(customer, email, password + "?");
        await LoginAsync(customer, email, password);
        await QueryAsync(customer, "query Me { me { firstName } }");
        await BuyAsync(customer, await CreateProductAsync(price: 10m, stock: 1), 1);
        await customer.PostAsJsonAsync("/checkout", new CheckoutRequest(Guid.NewGuid(), Home)); // refused
        await RefusePaymentAsync(customer);
        await customer.PostAsJsonAsync("/api/Account/forgot-password", new ForgotPasswordRequest(email));
        await FindAsync(a => a.Kind == ActivityKind.Consumer);
        await WaitUntilAsync(async () => (await Factory.ReadEmailsAsync(email)).Count == 2); // confirming, and the password

        _logs.Items.Should().Contain(l => l.FormattedMessage!.Contains("is paid, but gives no order"));
        var texts = _traces.Items.ToList()
            .SelectMany(a => a.TagObjects.Concat(a.Events.SelectMany(e => e.Tags)).Select(t => $"{a.DisplayName}: {t.Key}={t.Value}"))
            .Concat(_logs.Items.ToList().Select(l => $"{l.FormattedMessage} {l.Exception}"));

        string[] personal = [email, password, address, Home.Name, Home.Street];
        texts.Should().NotBeEmpty().And.NotContain(t => personal.Any(p => t.Contains(p, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public async Task Metrics_Should_CoverRequestsQueriesAndEvents()
    {
        await QueryAsync(_shop.CreateClient(), "{ products { nodes { id } } }");

        _shop.Services.GetService<MeterProvider>()?.ForceFlush();

        _metrics.Select(m => m.Name).Should().Contain(
            ["http.server.request.duration", "db.client.operation.duration", "dotnet.process.memory.working_set", "shop.events.waiting"]);
    }

    /// <summary>The customer pays, but another amount than the shop expects.</summary>
    private async Task RefusePaymentAsync(HttpClient customer)
    {
        Factory.ArePaymentMessagesArriving = false; // they go to another app, whose logs are not collected here
        try
        {
            var basket = await CreateBasketAsync(customer);
            await AddItemAsync(customer, basket, await CreateProductAsync(price: 10m, stock: 1), 1);
            var url = await StartPayingAsync(customer, basket);
            await RunningPayments.PayAsync(url);
            await Factory.QueryAsync(db => db.Database.ExecuteSqlAsync($"UPDATE Payments SET Amount = 1 WHERE BasketId = {basket}"));
            (await CheckAsync(customer, PaymentIdOf(url))).Should().Be("returning");
        }
        finally
        {
            Factory.ArePaymentMessagesArriving = true;
        }
    }

    private static bool IsSql(Activity activity) => activity.GetTagItem("db.query.text") is not null;

    /// <summary>A span is reported when it ends, which can be a moment after the response.</summary>
    private async Task<Activity> FindAsync(Func<Activity, bool> matches)
    {
        await WaitUntilAsync(() => Task.FromResult(_traces.Items.Any(matches)));
        return _traces.Items.First(matches);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _shop.DisposeAsync();

    /// <summary>Like the in-memory exporter, but safe to read while the app goes on.</summary>
    private class Collected<T> : BaseExporter<T> where T : class
    {
        public ConcurrentQueue<T> Items { get; } = new();

        public override ExportResult Export(in Batch<T> batch)
        {
            foreach (var item in batch) Items.Enqueue(item);
            return ExportResult.Success;
        }
    }
}
