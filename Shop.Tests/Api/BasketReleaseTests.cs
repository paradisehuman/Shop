using System.Net;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shop.Application.Contracts;
using Shop.Domain.Enums;

namespace Shop.Tests.Api;

/// <summary>The background job runs every second here, so these tests only make a basket look old and wait.</summary>
public class BasketReleaseTests(ShopApiFactory factory) : ApiTestBase(factory)
{
    [Fact]
    public async Task AbandonedBasket_Should_ReturnItsStock_And_StillBeBuyable()
    {
        var product = await CreateProductAsync(price: 10m, stock: 5);
        var customer = await CreateCustomerAsync();
        var abandoned = await CreateBasketAsync(customer);
        await AddItemAsync(customer, abandoned, product, 2);
        var inUse = await CreateBasketAsync(customer);
        await AddItemAsync(customer, inUse, product, 1);

        await MakeInactiveAsync(abandoned);

        await WaitUntilAsync(async () => await StockAsync(product) == 4);
        (await IsReservedAsync(abandoned)).Should().BeFalse();
        (await IsReservedAsync(inUse)).Should().BeTrue();

        await PurchaseAsync(customer, abandoned);
        (await StockAsync(product)).Should().Be(2);
    }

    /// <summary>
    /// EF Core turns this on when it creates the shop's database. Without it, a checkout that reads a basket while its
    /// stock is released can end in a deadlock.
    /// </summary>
    [Fact]
    public async Task Database_Should_LetReadsGoAheadOfWrites()
    {
        var isOn = await Factory.QueryAsync(db => db.Database
            .SqlQuery<bool>($"SELECT is_read_committed_snapshot_on AS Value FROM sys.databases WHERE name = DB_NAME()")
            .SingleAsync());

        isOn.Should().BeTrue();
    }

    [Fact]
    public async Task ReleaseDuringCheckout_Should_KeepTheStockRight()
    {
        var baskets = new List<(Guid Id, HttpClient Customer, Guid Product)>();
        for (var i = 0; i < 15; i++)
        {
            var customer = await CreateCustomerAsync();
            var product = await CreateProductAsync(price: 10m, stock: 5);
            var basket = await CreateBasketAsync(customer);
            await AddItemAsync(customer, basket, product, 2);
            baskets.Add((basket, customer, product));
        }

        var responses = baskets.Select(b => CheckoutAsync(b.Customer, b.Id)).ToList();
        await Task.WhenAll(baskets.Select(b => ReleaseAsync(b.Id)));
        var statuses = (await Task.WhenAll(responses)).Select(r => r.StatusCode).ToList();

        statuses.Should().BeSubsetOf([HttpStatusCode.OK, HttpStatusCode.Conflict]);
        foreach (var (basket, customer, product) in baskets)
        {
            var reserved = await IsReservedAsync(basket);
            (await StockAsync(product)).Should().Be(reserved ? 3 : 5);
            if (!await IsBeingPaidAsync(basket)) continue;

            reserved.Should().BeTrue();
            await PurchaseAsync(customer, basket); // continues the payment
            (await StockAsync(product)).Should().Be(3);
        }
    }

    private Task MakeInactiveAsync(Guid basket) =>
        Factory.QueryAsync(db => db.Baskets.Where(b => b.Id == basket)
            .ExecuteUpdateAsync(set => set.SetProperty(b => b.LastChangedAt, DateTimeOffset.UtcNow.AddHours(-1))));

    private async Task ReleaseAsync(Guid basket)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        try
        {
            await scope.ServiceProvider.GetRequiredService<IBasketService>()
                .ReleaseInactiveBasketAsync(basket, DateTimeOffset.UtcNow.AddMinutes(1));
        }
        catch (DbUpdateConcurrencyException)
        {
            // The checkout was faster.
        }
    }

    private Task<bool> IsReservedAsync(Guid basket) =>
        Factory.QueryAsync(db => db.Baskets.Where(b => b.Id == basket).SelectMany(b => b.Items).Select(i => i.IsReserved).SingleAsync());

    private Task<bool> IsBeingPaidAsync(Guid basket) =>
        Factory.QueryAsync(db => db.Baskets.AnyAsync(b => b.Id == basket && b.Status == BasketStatus.Paying));
}
