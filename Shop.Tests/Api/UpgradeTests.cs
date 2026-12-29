using AwesomeAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Shop.Domain.Entities;
using Shop.Domain.Enums;
using Shop.Domain.ValueObjects;
using Shop.Infrastructure.DataAccess;

namespace Shop.Tests.Api;

/// <summary>What a migration does with the data that is already there. Each test has a database of its own.</summary>
public class UpgradeTests(ShopApiFactory factory) : ApiTestBase(factory)
{
    /// <summary>For a while, cancelling a paid order didn't return the money.</summary>
    [Fact]
    public async Task OrdersThatWereCancelledBefore_Should_GetTheirMoneyBack()
    {
        var connection = new SqlConnectionStringBuilder(
            Factory.Services.GetRequiredService<IConfiguration>()["ConnectionStrings:DefaultConnection"]) { InitialCatalog = "Upgrade" };
        await using var db = new ShopDbContext(new DbContextOptionsBuilder<ShopDbContext>().UseSqlServer(connection.ConnectionString).Options);
        await db.Database.MigrateAsync("20261229152714_AddPayments");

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

    private static Payment NewPayment() =>
        new(Guid.NewGuid(), Guid.NewGuid(), new Price(95m), TestAddress.Home, DateTimeOffset.UtcNow);
}
