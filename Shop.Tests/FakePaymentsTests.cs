using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using AwesomeAssertions;

namespace Shop.Tests;

/// <summary>The fake payment provider by itself, over HTTP.</summary>
public class FakePaymentsTests : IAsyncLifetime
{
    private const string Return = "http://shop.test/payment/1";
    private readonly ShopThatAnswers _shop = new();
    private readonly RunningPayments _payments;
    private HttpClient _client = null!;

    public FakePaymentsTests() => _payments = new RunningPayments(_shop);

    [Fact]
    public async Task APayment_Should_StartOpen_WithAPage()
    {
        var payment = await StartAsync(Guid.NewGuid(), 95m);

        payment.Should().BeEquivalentTo(new { State = "open", Amount = 95m, IsRefunded = false });
        (await ReadPageAsync(payment.Url)).Should().Contain("$95.00").And.Contain("Shop");
    }

    [Fact]
    public async Task SameId_Should_GiveTheSamePayment()
    {
        var id = Guid.NewGuid();
        var first = await StartAsync(id, 95m);
        await RunningPayments.PayAsync(first.Url);

        var second = await StartAsync(id, 20m);

        second.Should().Be(first with { State = "paid" });
    }

    [Theory]
    [InlineData(0, "http://shop.test")]
    [InlineData(-1, "http://shop.test")]
    [InlineData(10, "javascript:alert(1)")]
    [InlineData(10, "/payment")]
    public async Task ABadPayment_Should_BeRefused(decimal amount, string returnUrl)
    {
        var response = await _client.PostAsJsonAsync("/payments", new { id = Guid.NewGuid(), amount, endsAt = Later(), returnUrl, notifyUrl = Return });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Paying_Should_LeadBackToTheShop()
    {
        var id = Guid.NewGuid();
        var url = (await StartAsync(id)).Url;

        var response = await RunningPayments.ClickAsync(url, "pay");

        response.StatusCode.Should().Be(HttpStatusCode.SeeOther);
        response.Headers.Location.Should().Be(Return);
        (await ReadAsync(id)).State.Should().Be("paid");
        (await RunningPayments.ClickAsync(url, "pay")).StatusCode.Should().Be(HttpStatusCode.SeeOther); // a double click
    }

    [Fact]
    public async Task PayingAndClosingAtOnce_Should_LeaveOneResult()
    {
        for (var i = 0; i < 50; i++)
        {
            var id = Guid.NewGuid();
            var url = (await StartAsync(id)).Url;

            var paying = RunningPayments.ClickAsync(url, "pay");
            var closing = PostAsync($"/payments/{id}/close");
            await Task.WhenAll(paying, closing);

            var closed = await closing;
            closed.State.Should().BeOneOf("paid", "closed");
            (await ReadAsync(id)).State.Should().Be(closed.State);
        }
    }

    [Fact]
    public async Task Decline_Should_KeepThePageOpen()
    {
        var id = Guid.NewGuid();
        var url = (await StartAsync(id)).Url;

        var response = await RunningPayments.ClickAsync(url, "decline");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Contain("The payment was declined.").And.Contain("value=\"pay\"");
        (await ReadAsync(id)).State.Should().Be("open");
    }

    [Fact]
    public async Task Leave_Should_CloseIt()
    {
        var id = Guid.NewGuid();
        var url = (await StartAsync(id)).Url;

        var response = await RunningPayments.ClickAsync(url, "leave");

        response.StatusCode.Should().Be(HttpStatusCode.SeeOther);
        response.Headers.Location.Should().Be(Return);
        await ExpectClosedAsync(id, url);
    }

    [Fact]
    public async Task TimeOver_Should_CloseIt()
    {
        var id = Guid.NewGuid();
        var url = (await StartAsync(id, endsAt: DateTimeOffset.UtcNow.AddSeconds(1.5))).Url;
        (await ReadAsync(id)).State.Should().Be("open");

        await Task.Delay(1600);

        await ExpectClosedAsync(id, url);
    }

    [Fact]
    public async Task APaidPayment_Should_StayPaid()
    {
        var id = Guid.NewGuid();
        var url = (await StartAsync(id, endsAt: DateTimeOffset.UtcNow.AddSeconds(1.5))).Url;
        await RunningPayments.PayAsync(url);

        await Task.Delay(1600);
        await RunningPayments.ClickAsync(url, "leave");

        (await PostAsync($"/payments/{id}/close")).State.Should().Be("paid");
        (await ReadPageAsync(url)).Should().Contain("is paid").And.NotContain("value=\"pay\"");
    }

    [Fact]
    public async Task Refund_Should_HappenOnce()
    {
        var id = Guid.NewGuid();
        var url = (await StartAsync(id)).Url;
        (await _client.PostAsync($"/payments/{id}/refund", null)).StatusCode.Should().Be(HttpStatusCode.Conflict); // not paid
        await RunningPayments.PayAsync(url);

        for (var i = 0; i < 2; i++) (await PostAsync($"/payments/{id}/refund")).IsRefunded.Should().BeTrue();

        (await ReadAsync(id)).Should().BeEquivalentTo(new { State = "paid", IsRefunded = true });
    }

    [Fact]
    public async Task Restart_Should_KeepPayments()
    {
        var (open, paid) = (Guid.NewGuid(), Guid.NewGuid());
        await StartAsync(open);
        await RunningPayments.PayAsync((await StartAsync(paid, 95m)).Url);

        await _payments.StopAsync();
        await _payments.StartAsync();

        (await ReadAsync(open)).State.Should().Be("open");
        (await ReadAsync(paid)).Should().BeEquivalentTo(new { State = "paid", Amount = 95m });
    }

    [Fact]
    public async Task Message_Should_BeRepeated_UntilTheShopAnswers()
    {
        _shop.Answers.Enqueue(HttpStatusCode.ServiceUnavailable);

        await RunningPayments.PayAsync((await StartAsync(Guid.NewGuid())).Url);

        await WaitForMessagesAsync(1, TimeSpan.FromSeconds(2));
        await WaitForMessagesAsync(2, TimeSpan.FromSeconds(2));
        await Task.Delay(TimeSpan.FromSeconds(1)); // longer than between two messages
        _shop.Messages.Should().Equal($"POST {Return}/notify", $"POST {Return}/notify");
    }

    [Fact]
    public async Task Message_Should_ArriveAfterARestart()
    {
        for (var i = 0; i < 100; i++) _shop.Answers.Enqueue(HttpStatusCode.ServiceUnavailable);
        await RunningPayments.PayAsync((await StartAsync(Guid.NewGuid())).Url);
        await WaitForMessagesAsync(1, TimeSpan.FromSeconds(2));
        await _payments.StopAsync();
        _shop.Answers.Clear();
        _shop.Messages.Clear();

        await _payments.StartAsync();

        await WaitForMessagesAsync(1, TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task Page_Should_HaveNoCardFields()
    {
        var url = (await StartAsync(Guid.NewGuid())).Url;

        var page = await ReadPageAsync(url);

        page.Should().Contain("This is a test. No real money moves.");
        page.Should().NotContain("<input");
        Regex.Matches(page, "<(?:button|select|textarea)[^>]* name=\"([^\"]*)\"").Select(m => m.Groups[1].Value).Should()
            .NotBeEmpty().And.OnlyContain(name => name == "action");
    }

    [Fact]
    public async Task Requests_Should_NeedTheKey()
    {
        var id = Guid.NewGuid();
        await StartAsync(id);
        using var stranger = _payments.CreateClient("wrong");
        using var nobody = new HttpClient { BaseAddress = new Uri(_payments.Address) };

        foreach (var client in new[] { stranger, nobody })
        {
            (await client.PostAsJsonAsync("/payments", new { })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await client.GetAsync($"/payments/{id}")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await client.PostAsync($"/payments/{id}/close", null)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await client.PostAsync($"/payments/{id}/refund", null)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        (await nobody.GetAsync("/health")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await ReadAsync(id)).State.Should().Be("open");
    }

    [Fact]
    public async Task AnUnknownPayment_Should_Be404()
    {
        var id = Guid.NewGuid();

        (await _client.GetAsync($"/payments/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await _client.PostAsync($"/payments/{id}/close", null)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await _client.PostAsync($"/payments/{id}/refund", null)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await _client.GetAsync($"/pay/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await RunningPayments.ClickAsync($"{_payments.Address}/pay/{id}", "pay")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private async Task ExpectClosedAsync(Guid id, string url)
    {
        (await ReadAsync(id)).State.Should().Be("closed");
        (await ReadPageAsync(url)).Should().Contain("has ended").And.Contain(Return).And.NotContain("value=\"pay\"");
        await RunningPayments.ClickAsync(url, "pay");
        (await ReadAsync(id)).State.Should().Be("closed");
    }

    private static DateTimeOffset Later() => DateTimeOffset.UtcNow.AddMinutes(15);

    private async Task<Answer> StartAsync(Guid id, decimal amount = 10m, DateTimeOffset? endsAt = null)
    {
        var response = await _client.PostAsJsonAsync("/payments",
            new { id, amount, endsAt = endsAt ?? Later(), returnUrl = Return, notifyUrl = $"{Return}/notify" });
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<Answer>())!;
    }

    private async Task<Answer> ReadAsync(Guid id) => (await _client.GetFromJsonAsync<Answer>($"/payments/{id}"))!;

    private async Task<Answer> PostAsync(string path)
    {
        var response = await _client.PostAsync(path, null);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<Answer>())!;
    }

    private static async Task<string> ReadPageAsync(string url)
    {
        using var browser = new HttpClient();
        return await browser.GetStringAsync(url);
    }

    private async Task WaitForMessagesAsync(int count, TimeSpan time)
    {
        var until = DateTime.UtcNow + time;
        while (_shop.Messages.Count < count && DateTime.UtcNow < until) await Task.Delay(50);
        _shop.Messages.Should().HaveCount(count);
    }

    public async Task InitializeAsync()
    {
        await _payments.StartAsync();
        _client = _payments.CreateClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _payments.DisposeAsync();
    }

    private record Answer(string Url, string State, decimal Amount, bool IsRefunded);

    /// <summary>Answers 204, or first what is waiting in Answers.</summary>
    private class ShopThatAnswers : HttpMessageHandler
    {
        public ConcurrentQueue<HttpStatusCode> Answers { get; } = new();
        public ConcurrentQueue<string> Messages { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Messages.Enqueue($"{request.Method} {request.RequestUri}");
            return Task.FromResult(new HttpResponseMessage(Answers.TryDequeue(out var status) ? status : HttpStatusCode.NoContent));
        }
    }
}
