using System.Net.Http.Headers;
using FakePayments;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace Shop.Tests;

/// <summary>
/// The fake payment provider, on a free port of this machine and without Docker. After stopping and starting, it has the
/// same port and the same payments, like its container.
/// </summary>
/// <param name="shop">Receives the messages to the shop. Without it, they really go to their address.</param>
public sealed class RunningPayments(HttpMessageHandler? shop = null) : IAsyncDisposable
{
    public const string Key = "only for these tests";
    private static readonly HttpClient Browser = new(new HttpClientHandler { AllowAutoRedirect = false });
    private readonly string _folder = Directory.CreateTempSubdirectory("payments-").FullName;
    private WebApplication? _app;

    /// <summary>Where the app listens. Known after the first start.</summary>
    public string Address { get; private set; } = "http://127.0.0.1:0";

    public async Task StartAsync()
    {
        _app = PaymentsApp.Build([$"--Urls={Address}", $"--Key={Key}", $"--DataFolder={_folder}", "--MessageInterval=00:00:00.5"], shop);
        await _app.StartAsync();
        Address = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        _app.Configuration["PublicUrl"] = Address;
    }

    public async Task StopAsync()
    {
        if (_app is not null) await _app.DisposeAsync();
        _app = null;
    }

    /// <summary>What the shop calls.</summary>
    public HttpClient CreateClient(string key = Key) => new()
    {
        BaseAddress = new Uri(Address),
        DefaultRequestHeaders = { Authorization = new AuthenticationHeaderValue("Bearer", key) }
    };

    /// <summary>What a customer does on the payment page: "pay", "decline" or "leave". Doesn't follow them back to the shop.</summary>
    public static Task<HttpResponseMessage> ClickAsync(string url, string action) =>
        Browser.PostAsync(url, new FormUrlEncodedContent([KeyValuePair.Create("action", action)]));

    public static async Task PayAsync(string url)
    {
        var response = await ClickAsync(url, "pay");
        if ((int)response.StatusCode != 303) throw new InvalidOperationException($"Paying gave {response.StatusCode}.");
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        Directory.Delete(_folder, recursive: true);
    }
}
