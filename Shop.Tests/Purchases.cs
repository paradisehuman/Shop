using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Shop.Application.Services;
using Shop.Domain.Contracts;
using Shop.Domain.Enums;
using Shop.Infrastructure.DataAccess;
using Shop.Infrastructure.Repositories;

namespace Shop.Tests;

/// <summary>Buys something with the real services and repositories. Only the payment provider is not real.</summary>
public static class Purchases
{
    public static CheckoutService CreateCheckout(ShopDbContext db, IPaymentProvider provider)
    {
        var baskets = new BasketRepository(db);
        return new CheckoutService(new BasketService(baskets, new ProductService(new ProductRepository(db)), new CustomerRepository(db)),
            baskets, new DiscountService(new DiscountRepository(db)), new PaymentRepository(db), provider,
            CreatePayments(db, provider), CreatePurchases(db));
    }

    public static PaymentService CreatePayments(ShopDbContext db, IPaymentProvider provider) =>
        new(new PaymentRepository(db), new BasketRepository(db), provider, CreatePurchases(db), NullLogger<PaymentService>.Instance);

    /// <summary>Checks out, pays and comes back to the shop.</summary>
    public static async Task BuyAsync(ShopDbContext db, Guid basket, Guid customer, decimal? expectedTotal = null)
    {
        var provider = new TestPayments();
        if (await CreateCheckout(db, provider).CheckoutAsync(basket, customer, TestAddress.Home, expectedTotal) is null) return;

        var payment = await db.Payments.AsNoTracking().SingleAsync(p => p.BasketId == basket && p.Status == PaymentStatus.Open);
        provider.Pay(payment.Id);
        await CreatePayments(db, provider).CheckAsync(payment.Id, customer);
    }

    private static PurchaseService CreatePurchases(ShopDbContext db) =>
        new(new OrderRepository(db), new DiscountService(new DiscountRepository(db)));
}
