using AwesomeAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Shop.Application.Services;
using Shop.Domain.Entities;
using Shop.Domain.Enums;
using Shop.Domain.ValueObjects;
using Shop.Infrastructure.DataAccess;
using Shop.Infrastructure.Repositories;

namespace Shop.Tests.Api;

/// <summary>What a migration does with the data that is already there. Each test has a database of its own.</summary>
public class UpgradeTests(ShopApiFactory factory) : ApiTestBase(factory)
{
    /// <summary>For a while, cancelling a paid order didn't return the money.</summary>
    [Fact]
    public async Task OrdersThatWereCancelledBefore_Should_GetTheirMoneyBack()
    {
        await using var db = await CreateDatabaseAsync("Upgrade", "20261229152714_AddPayments");

        var (cancelled, kept, notPaid) = (NewPayment(), NewPayment(), NewPayment());
        cancelled.Complete();
        kept.Complete();
        notPaid.EndUnpaid(isCertain: true);
        var orders = new[] { cancelled, kept, null }
            .Select(p => new Order(Guid.NewGuid(), [], new Price(95m), TestAddress.Home, payment: p)).ToList();
        db.AddRange(orders);
        db.Add(notPaid);
        foreach (var order in new[] { orders[0], orders[2] }) db.Entry(order).Property(o => o.CancelledAt).CurrentValue = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        await db.Database.MigrateAsync();

        var after = await db.Payments.ToDictionaryAsync(p => p.Id);
        after[cancelled.Id].Status.Should().Be(PaymentStatus.Returning);
        after[cancelled.Id].ReturningSince.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
        after[cancelled.Id].NextTryOn.Should().Be(after[cancelled.Id].ReturningSince);
        after[kept.Id].Should().BeEquivalentTo(new { Status = PaymentStatus.Completed, NextTryOn = (DateTimeOffset?)null });
        after[notPaid.Id].Should().BeEquivalentTo(new { Status = PaymentStatus.NotPaid, NextTryOn = (DateTimeOffset?)null });
    }

    [Fact]
    public async Task OrdersFromBefore_Should_BeReturnable()
    {
        await using var db = await CreateDatabaseAsync("UpgradeReturns", "20261229173017_RefundCancelledOrders");
        var customer = db.Add(new Customer("Sara")).Entity;
        var product = db.Add(new Product("picture", "Mug", "Description", new Price(20m), new Stock(5))).Entity;
        await db.SaveChangesAsync();
        var basket = new Basket(customer.Id);
        basket.AddItem(product, 2).Reserve();
        var payment = new Payment(customer.Id, basket.Id, new Price(38m), TestAddress.Home, DateTimeOffset.UtcNow);
        payment.Complete();
        var order = new Order(customer.Id, basket.Items, new Price(38m), TestAddress.Home, usedDiscount: true, payment);
        order.Ship();
        db.Add(order);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        await db.Database.MigrateAsync();

        var orders = new OrderRepository(db);
        (await orders.GetDiscountTotalAsync()).Should().Be(2m);
        var returns = new ReturnService(orders, new ProductRepository(db), new DiscountRepository(db));
        var parcel = await returns.RegisterAsync(order.Id, customer.Id, [(product.Id, 1)]);
        db.ChangeTracker.Clear();
        await returns.ReceiveAsync(order.Id, parcel, new Dictionary<Guid, int> { [product.Id] = 1 });
        db.ChangeTracker.Clear();

        (await orders.GetByIdAsync(order.Id))!.Returns.Should().ContainSingle().Which.Should()
            .BeEquivalentTo(new { Id = parcel, Status = ReturnStatus.Refunding, Amount = new { Value = 19m } });
        (await db.Products.SingleAsync()).Stock.Quantity.Should().Be(4);
        (await orders.GetDiscountTotalAsync()).Should().Be(1m);

        // The time that closing gives must survive the database.
        var missing = await returns.RegisterAsync(order.Id, customer.Id, [(product.Id, 1)]);
        db.ChangeTracker.Clear();
        await returns.CloseAsync(order.Id, missing);
        db.ChangeTracker.Clear();
        (await orders.GetByIdAsync(order.Id))!.Returns.Single(r => r.Id == missing).ClosedAt.Should()
            .BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
    }

    private async Task<ShopDbContext> CreateDatabaseAsync(string name, string migration)
    {
        var connection = new SqlConnectionStringBuilder(
            Factory.Services.GetRequiredService<IConfiguration>()["ConnectionStrings:DefaultConnection"]) { InitialCatalog = name };
        var db = new ShopDbContext(new DbContextOptionsBuilder<ShopDbContext>().UseSqlServer(connection.ConnectionString).Options);
        await db.Database.MigrateAsync(migration);
        return db;
    }

    private static Payment NewPayment() =>
        new(Guid.NewGuid(), Guid.NewGuid(), new Price(95m), TestAddress.Home, DateTimeOffset.UtcNow);
}
