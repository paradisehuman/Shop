using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Shop.Controllers;

namespace Shop.Tests.Api;

/// <summary>Shares one running app between the API test classes, because its containers are slow to start.</summary>
[CollectionDefinition(Name)]
public class ApiCollection : ICollectionFixture<ShopApiFactory>
{
    public const string Name = "Api";
}

[Collection(ApiCollection.Name)]
public abstract class ApiTestBase(ShopApiFactory factory)
{
    protected const string Password = "correct horse";
    protected static readonly AddressRequest Home = new("Sara Miller", "12 Lake Road", "K1A 0B1", "Ottawa", "Canada");

    protected ShopApiFactory Factory { get; } = factory;
    /// <summary>A visitor who is not signed in.</summary>
    protected HttpClient Client { get; } = factory.CreateClient();

    protected async Task<Guid> CreateProductAsync(decimal price, int stock, string title = "Product") =>
        await CreateAsync(await Factory.GetAdminAsync(), "/api/Product",
            new CreateProductRequest("picture", title, "Description", price, stock));

    /// <summary>A new customer who is signed in: the client keeps their cookie.</summary>
    protected async Task<HttpClient> CreateCustomerAsync()
    {
        var customer = Factory.CreateClient();
        (await RegisterAsync(customer, NewEmail())).StatusCode.Should().Be(HttpStatusCode.OK);
        return customer;
    }

    /// <summary>One who gets emails about purchases.</summary>
    protected async Task<(HttpClient Client, string Email)> CreateConfirmedCustomerAsync()
    {
        var (customer, email) = (Factory.CreateClient(), NewEmail());
        (await RegisterAsync(customer, email)).StatusCode.Should().Be(HttpStatusCode.OK);
        await Factory.QueryAsync(db => db.Users.Where(a => a.Email == email)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.EmailConfirmed, true)));
        return (customer, email);
    }

    protected static string NewEmail() => $"{Guid.NewGuid():N}@example.com";

    protected static Task<HttpResponseMessage> RegisterAsync(HttpClient client, string email,
        string password = Password, string firstName = "Test") =>
        client.PostAsJsonAsync("/api/Account/register", new RegisterRequest(firstName, email, password));

    protected static Task<HttpResponseMessage> LoginAsync(HttpClient client, string email, string password) =>
        client.PostAsJsonAsync("/api/Account/login", new LoginRequest(email, password));

    protected static async Task<Guid> CreateBasketAsync(HttpClient customer) =>
        await CreateAsync<object?>(customer, "/api/Basket", null);

    private static async Task<Guid> CreateAsync<TRequest>(HttpClient client, string path, TRequest request)
    {
        var response = await client.PostAsJsonAsync(path, request);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<CreatedIdResponse>())!.Id;
    }

    protected static Task<HttpResponseMessage> AddItemAsync(HttpClient customer, Guid basket, Guid product, int quantity) =>
        customer.PutAsJsonAsync("/api/Basket", new AddBasketItemRequest(basket, product, quantity));

    protected static Task<HttpResponseMessage> ChangeQuantityAsync(HttpClient customer, Guid basket, Guid product, int quantity) =>
        customer.PutAsJsonAsync($"/api/Basket/{basket}/items/{product}", new { quantity });

    protected static Task<HttpResponseMessage> CheckoutAsync(HttpClient customer, Guid basket, decimal? expectedTotal = null) =>
        customer.PostAsJsonAsync("/checkout", new CheckoutRequest(basket, Home, expectedTotal));

    protected static async Task<Guid> BuyAsync(HttpClient customer, Guid product, int quantity)
    {
        var basket = await CreateBasketAsync(customer);
        (await AddItemAsync(customer, basket, product, quantity)).StatusCode.Should().Be(HttpStatusCode.OK);
        await PurchaseAsync(customer, basket);
        return basket;
    }

    /// <summary>Checks out, pays and comes back to the shop. Then the order exists.</summary>
    protected static async Task PurchaseAsync(HttpClient customer, Guid basket, decimal? expectedTotal = null)
    {
        var url = await StartPayingAsync(customer, basket, expectedTotal);
        await RunningPayments.PayAsync(url);
        (await CheckAsync(customer, PaymentIdOf(url))).Should().Be("completed");
    }

    /// <summary>Checks out and returns the address of the payment page.</summary>
    protected static async Task<string> StartPayingAsync(HttpClient customer, Guid basket, decimal? expectedTotal = null)
    {
        var response = await CheckoutAsync(customer, basket, expectedTotal);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<CheckoutResponse>())!.PaymentUrl!;
    }

    protected static Guid PaymentIdOf(string url) => Guid.Parse(url.Split('/')[^1]);

    /// <summary>Returns the status, such as "completed".</summary>
    protected static async Task<string> CheckAsync(HttpClient customer, Guid payment)
    {
        var response = await customer.PostAsync($"/api/Payment/{payment}/check", null);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<PaymentResponse>())!.Status;
    }

    protected Task<int> StockAsync(Guid product) =>
        Factory.QueryAsync(db => db.Products.Where(p => p.Id == product).Select(p => p.Stock.Quantity).SingleAsync());

    /// <summary>Waits for a background job.</summary>
    protected static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        for (var i = 0; i < 100; i++)
        {
            if (await condition()) return;
            await Task.Delay(200);
        }

        throw new TimeoutException("The background job did not finish in time.");
    }

    protected static async Task ExpectErrorAsync(HttpResponseMessage response, int status, string detail)
    {
        ((int)response.StatusCode).Should().Be(status);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        (await response.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail.Should().Be(detail);
    }

    protected static async Task<JsonElement> QueryAsync(HttpClient client, string query)
    {
        var result = await SendAsync(client, query);
        result.TryGetProperty("errors", out var errors).Should().BeFalse($"the query should succeed, but got {errors}");
        return result.GetProperty("data");
    }

    protected static async Task<JsonElement> QueryErrorAsync(HttpClient client, string query)
    {
        var result = await SendAsync(client, query);
        return result.GetProperty("errors").EnumerateArray().Should().ContainSingle().Subject;
    }

    protected static async Task<JsonElement> SendAsync(HttpClient client, string query)
    {
        var response = await client.PostAsJsonAsync("/graphql", new { query });
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
