using System.Net;
using System.Net.Http.Json;
using AwesomeAssertions;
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
    protected ShopApiFactory Factory { get; } = factory;
    protected HttpClient Client { get; } = factory.CreateClient();

    protected async Task<Guid> CreateProductAsync(decimal price, int stock, string title = "Product") =>
        await CreateAsync("/api/Product", new CreateProductRequest("picture", title, "Description", price, stock));

    protected async Task<Guid> CreateCustomerAsync() =>
        await CreateAsync("/api/Customer", new CreateCustomerRequest("Test"));

    protected async Task<Guid> CreateBasketAsync(Guid customer) =>
        await CreateAsync("/api/Basket", new CreateBasketRequest(customer));

    protected async Task<Guid> CreateAsync<TRequest>(string path, TRequest request)
    {
        var response = await Client.PostAsJsonAsync(path, request);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<CreatedIdResponse>())!.Id;
    }

    protected Task<HttpResponseMessage> AddItemAsync(Guid basket, Guid product, int quantity) =>
        Client.PutAsJsonAsync("/api/Basket", new AddBasketItemRequest(basket, product, quantity));

    protected Task<HttpResponseMessage> CheckoutAsync(Guid basket, Guid customer) =>
        Client.PostAsJsonAsync("/checkout", new CheckoutRequest(basket, customer));

    protected async Task<Guid> BuyAsync(Guid customer, Guid product, int quantity)
    {
        var basket = await CreateBasketAsync(customer);
        (await AddItemAsync(basket, product, quantity)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await CheckoutAsync(basket, customer)).StatusCode.Should().Be(HttpStatusCode.OK);
        return basket;
    }

    protected Task<int> StockAsync(Guid product) =>
        Factory.QueryAsync(db => db.Products.Where(p => p.Id == product).Select(p => p.Stock.Quantity).SingleAsync());
}
