using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using Shop.Domain.Contracts;
using Shop.Domain.Exceptions;
using Shop.Infrastructure.Options;

namespace Shop.Infrastructure.Payments;

/// <summary>Talks to the app in fake-payments. A real provider would need another class like this one.</summary>
public class PaymentProvider(
    HttpClient client,
    IOptions<PaymentOptions> options,
    IOptions<EmailOptions> email,
    ILogger<PaymentProvider> logger)
    : IPaymentProvider
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public TimeSpan TimeLimit => options.Value.TimeLimit;

    public static void Configure(HttpClient client, PaymentOptions options)
    {
        client.BaseAddress = new Uri(options.Url);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", options.Key);
        client.Timeout = TimeSpan.FromSeconds(5);
    }

    public async Task<string> StartAsync(Guid id, decimal amount, DateTimeOffset endsAt)
    {
        var payment = await SendAsync(HttpMethod.Post, "/payments", new
        {
            id,
            amount,
            endsAt,
            returnUrl = $"{email.Value.ShopUrl.TrimEnd('/')}/payment/{id}",
            notifyUrl = $"{options.Value.NotifyUrl.TrimEnd('/')}/api/Payment/{id}/notify"
        });
        return payment?.Url ?? throw new PaymentUnavailableException();
    }

    public async Task<ProviderPayment?> GetAsync(Guid id) => Read(await SendAsync(HttpMethod.Get, $"/payments/{id}"));

    public async Task<ProviderPayment?> CloseAsync(Guid id) => Read(await SendAsync(HttpMethod.Post, $"/payments/{id}/close"));

    public async Task RefundAsync(Guid id)
    {
        var payment = await SendAsync(HttpMethod.Post, $"/payments/{id}/refund");
        if (payment is not { IsRefunded: true })
            throw new InvalidOperationException($"The payment provider did not refund payment {id}. Does it still know it?");
    }

    public async Task RefundPartAsync(Guid id, Guid refundId, decimal amount)
    {
        if (await SendAsync(HttpMethod.Post, $"/payments/{id}/refunds/{refundId}", new { amount }) is null)
            throw new InvalidOperationException($"The payment provider did not refund part of payment {id}. Does it still know it?");
    }

    public async Task<bool> AnswersAsync(CancellationToken cancellationToken)
    {
        try
        {
            // Asks for a payment that can't exist, and not for its health, because that would say nothing about the key.
            using var response = await client.GetAsync($"/payments/{Guid.Empty}", cancellationToken);
            return response.StatusCode == HttpStatusCode.NotFound;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            return false;
        }
    }

    /// <summary>Null if the provider doesn't know the payment, or refuses this step for it.</summary>
    private async Task<Answer?> SendAsync(HttpMethod method, string path, object? body = null)
    {
        try
        {
            using var request = new HttpRequestMessage(method, path);
            if (body is not null) request.Content = JsonContent.Create(body);
            using var response = await client.SendAsync(request);
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Conflict) return null;

            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<Answer>(Json);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or JsonException)
        {
            logger.LogWarning("The payment provider did not answer as expected: {Reason}", exception.Message);
            throw new PaymentUnavailableException();
        }
    }

    private static ProviderPayment? Read(Answer? payment) => payment is null ? null : new ProviderPayment(payment.State, payment.Amount);

    private record Answer(string Url, ProviderPaymentState State, decimal Amount, bool IsRefunded);
}
