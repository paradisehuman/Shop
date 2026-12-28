using System.Net;
using System.Net.Http.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Shop.Tests.Api;

/// <summary>Each test has its own app with low limits. The other tests have none that they could reach.</summary>
public class RequestLimitTests(ShopApiFactory factory) : ApiTestBase(factory), IAsyncLifetime
{
    private const string TooMany = "Too many requests. Please try again in a minute.";
    private readonly WebApplicationFactory<Program> _shop = factory.WithWebHostBuilder(builder => builder
        .UseSetting("RequestLimits:SignInsPerMinute", "3")
        .UseSetting("RequestLimits:RequestsPerMinute", "10"));

    [Fact]
    public async Task SigningInAndRegistering_Should_BeLimited_ForEachAddress()
    {
        var visitor = CreateVisitor("203.0.113.1");
        for (var i = 0; i < 2; i++) (await LoginAsync(visitor, NewEmail(), "wrong")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await RegisterAsync(visitor, NewEmail())).StatusCode.Should().Be(HttpStatusCode.OK);

        var refused = await LoginAsync(visitor, NewEmail(), "wrong");

        await ExpectErrorAsync(refused, 429, TooMany);
        refused.Headers.RetryAfter!.Delta.Should().BePositive().And.BeLessThanOrEqualTo(TimeSpan.FromMinutes(1));
        await ExpectErrorAsync(await RegisterAsync(CreateVisitor("203.0.113.1"), NewEmail()), 429, TooMany);
        (await visitor.GetAsync("/api/Order")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await RegisterAsync(CreateVisitor("203.0.113.2"), NewEmail())).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Requests_Should_BeLimited_ForEachCustomer()
    {
        // They share an address, like people in one office.
        var (first, second) = (CreateVisitor("203.0.113.3"), CreateVisitor("203.0.113.3"));
        await RegisterAsync(first, NewEmail());
        await RegisterAsync(second, NewEmail());
        for (var i = 0; i < 10; i++) (await first.GetAsync("/api/Order")).StatusCode.Should().Be(HttpStatusCode.OK);

        await ExpectErrorAsync(await first.GetAsync("/api/Order"), 429, TooMany);
        await ExpectErrorAsync(await first.PostAsJsonAsync("/graphql", new { query = "{ orders { id } }" }), 429, TooMany);

        (await second.GetAsync("/api/Order")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Visitors_Should_BeLimited_ButNotTheHealthCheck()
    {
        const string products = "/graphql?query={products{nodes{id}}}";
        var visitor = CreateVisitor("203.0.113.4");
        for (var i = 0; i < 15; i++) (await visitor.GetAsync("/health")).StatusCode.Should().Be(HttpStatusCode.OK);
        for (var i = 0; i < 10; i++) (await visitor.GetAsync(products)).StatusCode.Should().Be(HttpStatusCode.OK);

        await ExpectErrorAsync(await visitor.GetAsync(products), 429, TooMany);

        (await visitor.GetAsync("/health")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await CreateVisitor("203.0.113.5").GetAsync(products)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    /// <summary>The address is what nginx writes into this header.</summary>
    private HttpClient CreateVisitor(string address)
    {
        var visitor = _shop.CreateClient();
        visitor.DefaultRequestHeaders.Add("X-Forwarded-For", address);
        return visitor;
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _shop.DisposeAsync();
}
