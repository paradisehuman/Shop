using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shop.Application.Contracts;
using Shop.Controllers;
using Shop.Domain.Entities;
using Shop.Infrastructure.Cleanup;
using Shop.Infrastructure.DataAccess;
using Shop.Infrastructure.Inbox;

namespace Shop.Tests.Api;

/// <summary>
/// The cleanup runs every second here. Tests that need a certain moment call it themselves, with baskets that are too
/// young for the background jobs.
/// </summary>
public class CleanupTests(ShopApiFactory factory) : ApiTestBase(factory)
{
    [Fact]
    public async Task OldOpenBasket_Should_ReturnItsStock_And_BeDeleted()
    {
        var product = await CreateProductAsync(price: 10m, stock: 5);
        var (customer, basket) = await FillBasketAsync(product, 2);
        var (_, younger) = await FillBasketAsync(product, 1);
        await ChangeAgeAsync(younger, TimeSpan.FromDays(89));

        await ChangeAgeAsync(basket, TimeSpan.FromDays(91));

        await WaitUntilDeletedAsync(basket);
        await WaitUntilAsync(async () => await StockAsync(product) == 5);
        (await ExistsAsync(younger)).Should().BeTrue();
        (await Factory.QueryAsync(db => db.Set<BasketItem>().CountAsync(i => i.Product.Id == product))).Should().Be(1);
        (await QueryAsync(customer, "{ openBasket { id } }")).GetProperty("openBasket").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task OldBoughtBasket_Should_BeDeleted_And_LeaveTheOrderAndTheDiscountTotal()
    {
        const string discountTotal = "/api/Basket/get-all-discounted-prices";
        var admin = await Factory.GetAdminAsync();
        var product = await CreateProductAsync(price: 100m, stock: 5);
        var customer = await CreateCustomerAsync();
        await BuyAsync(customer, product, quantity: 1);
        var discounted = await BuyAsync(customer, product, quantity: 2);
        var total = await admin.GetFromJsonAsync<decimal>(discountTotal);
        total.Should().BeGreaterThanOrEqualTo(10m);

        await ChangeAgeAsync(discounted, TimeSpan.FromDays(91));

        await WaitUntilDeletedAsync(discounted);
        (await admin.GetFromJsonAsync<decimal>(discountTotal)).Should().Be(total);
        (await customer.GetFromJsonAsync<List<OrderResponse>>("/api/Order"))!.Select(o => o.TotalPrice).Should().Equal(190m, 100m);
        (await StockAsync(product)).Should().Be(2);
    }

    [Fact]
    public async Task BasketWithStock_Should_NotBeDeleted()
    {
        var product = await CreateProductAsync(price: 10m, stock: 5);
        var (customer, basket) = await FillBasketAsync(product, 2);
        var empty = await CreateBasketAsync(customer);
        await ChangeAgeAsync(basket, TimeSpan.FromMinutes(10));
        await ChangeAgeAsync(empty, TimeSpan.FromMinutes(10));

        await DeleteBasketsAsync();

        (await ExistsAsync(basket)).Should().BeTrue();
        (await ExistsAsync(empty)).Should().BeFalse();
        (await StockAsync(product)).Should().Be(3);
    }

    [Fact]
    public async Task BasketThatIsChangedDuringTheCleanup_Should_Stay()
    {
        var product = await CreateProductAsync(price: 10m, stock: 5);
        var customer = await CreateCustomerAsync();
        var basket = await CreateBasketAsync(customer);
        await ChangeAgeAsync(basket, TimeSpan.FromMinutes(10));

        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopDbContext>();
        var customerId = await db.Baskets.Where(b => b.Id == basket).Select(b => b.CustomerId).SingleAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await scope.ServiceProvider.GetRequiredService<IBasketService>().AddItemToBasketAsync(basket, customerId, product, 2);

        // It still finds the old basket, and then has to wait for the change.
        var cleanup = DeleteBasketsAsync();
        await Task.Delay(TimeSpan.FromSeconds(1));
        cleanup.IsCompleted.Should().BeFalse();
        await transaction.CommitAsync();
        await cleanup;

        (await StockAsync(product)).Should().Be(3);
        (await CheckoutAsync(customer, basket)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ManyOldBaskets_Should_AllBeDeleted()
    {
        var customer = await CreateCustomerAsync();
        var first = await CreateBasketAsync(customer);
        var customerId = await Factory.QueryAsync(db => db.Baskets.Where(b => b.Id == first).Select(b => b.CustomerId).SingleAsync());
        await Factory.QueryAsync(db => db.Database.ExecuteSqlAsync($"""
            INSERT INTO Baskets (Id, CustomerId, Status, LastChangedAt)
            SELECT TOP 1200 NEWID(), {customerId}, 'Active', DATEADD(minute, -10, SYSUTCDATETIME())
            FROM sys.all_objects a CROSS JOIN sys.all_objects b
            """));

        (await DeleteBasketsAsync()).Should().BeGreaterThanOrEqualTo(1200);

        (await Factory.QueryAsync(db => db.Baskets.Where(b => b.CustomerId == customerId).Select(b => b.Id).ToListAsync()))
            .Should().Equal(first);
    }

    [Fact]
    public async Task OldInboxRows_Should_BeDeleted()
    {
        var (old, younger) = (Guid.NewGuid(), Guid.NewGuid());
        await Factory.QueryAsync(async db =>
        {
            db.InboxMessages.AddRange(new InboxMessage(younger, "Test"), new InboxMessage(old, "Test"));
            return await db.SaveChangesAsync();
        });
        await ChangeHandledOnAsync(younger, TimeSpan.FromDays(29));

        await ChangeHandledOnAsync(old, TimeSpan.FromDays(31));

        await WaitUntilAsync(async () => !await IsInInboxAsync(old));
        (await IsInInboxAsync(younger)).Should().BeTrue();
    }

    private async Task<(HttpClient Customer, Guid Basket)> FillBasketAsync(Guid product, int quantity)
    {
        var customer = await CreateCustomerAsync();
        var basket = await CreateBasketAsync(customer);
        (await AddItemAsync(customer, basket, product, quantity)).StatusCode.Should().Be(HttpStatusCode.OK);
        return (customer, basket);
    }

    private async Task<int> DeleteBasketsAsync()
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<OldDataCleaner>()
            .DeleteBasketsAsync(DateTimeOffset.UtcNow.AddMinutes(-5));
    }

    private Task ChangeAgeAsync(Guid basket, TimeSpan age) =>
        Factory.QueryAsync(db => db.Baskets.Where(b => b.Id == basket)
            .ExecuteUpdateAsync(set => set.SetProperty(b => b.LastChangedAt, DateTimeOffset.UtcNow - age)));

    private Task ChangeHandledOnAsync(Guid eventId, TimeSpan age) =>
        Factory.QueryAsync(db => db.InboxMessages.Where(m => m.EventId == eventId)
            .ExecuteUpdateAsync(set => set.SetProperty(m => m.HandledOn, DateTime.UtcNow - age)));

    private Task<bool> ExistsAsync(Guid basket) => Factory.QueryAsync(db => db.Baskets.AnyAsync(b => b.Id == basket));

    private Task<bool> IsInInboxAsync(Guid eventId) =>
        Factory.QueryAsync(db => db.InboxMessages.AnyAsync(m => m.EventId == eventId));

    private Task WaitUntilDeletedAsync(Guid basket) => WaitUntilAsync(async () => !await ExistsAsync(basket));
}
