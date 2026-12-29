using Shop.Application.Contracts;
using Shop.Domain.Contracts;
using Shop.Domain.Entities;
using Shop.Domain.Enums;
using Shop.Domain.Exceptions;
using Shop.Domain.ValueObjects;

namespace Shop.Application.Services;

public class CheckoutService(
    IBasketService basketService,
    IBasketRepository basketRepository,
    IDiscountService discountService,
    IPaymentRepository paymentRepository,
    IPaymentProvider provider,
    IPaymentService paymentService,
    IPurchaseService purchaseService)
    : ICheckoutService
{
    public async Task<string?> CheckoutAsync(Guid basketId, Guid customerId, Address address, decimal? expectedTotal = null)
    {
        var basket = basketService.GetBasket(basketId, customerId);
        var open = await paymentRepository.GetOpenAsync(customerId);

        if (basket.Status == BasketStatus.Paying && open?.BasketId == basketId)
        {
            if (open.EndsAt > DateTimeOffset.UtcNow) return await ContinueAsync(open, address, expectedTotal);

            // The customer was faster than the background job. They may have paid, or can start again.
            await paymentService.SettleOverdueAsync(open.Id);
            basket = basketService.GetBasket(basketId, customerId);
            open = await paymentRepository.GetOpenAsync(customerId);
        }

        if (basket.Status == BasketStatus.Completed || basket.Items.Count == 0)
        {
            throw new BusinessRuleException("Cannot check out an empty or completed basket.");
        }

        if (open is not null && open.BasketId != basketId) throw new BusinessRuleException(IPaymentRepository.PayingForAnotherBasket);

        return await StartAsync(basket, address, expectedTotal);
    }

    private async Task<string?> StartAsync(Basket basket, Address address, decimal? expectedTotal)
    {
        basket.ReserveItems();
        basket.StartPaying(discountService.GetActiveDiscount(basket.CustomerId));

        // Whole cents, rounded like the database does it.
        var total = Math.Round(basket.TotalPrice.Value, 2, MidpointRounding.AwayFromZero);
        ExpectTotal(expectedTotal, total);

        if (total == 0)
        {
            purchaseService.Complete(basket, new Price(total), address, payment: null);
            await basketRepository.SaveAsync(basket);
            return null;
        }

        var payment = new Payment(basket.CustomerId, basket.Id, new Price(total), address, DateTimeOffset.UtcNow + provider.TimeLimit);
        paymentRepository.Add(payment);
        // Saves the payment, the basket and the stock together. If the shop stops after this, the payment ends with its time.
        await paymentRepository.SaveAsync(payment);

        try
        {
            return await provider.StartAsync(payment.Id, total, payment.EndsAt);
        }
        catch (PaymentUnavailableException)
        {
            payment.EndUnpaid(isCertain: false);
            basket.StopPaying();
            // If this fails, the customer has continued in another tab, and may be paying there.
            if (!await paymentRepository.TrySaveAsync(payment)) throw;

            throw new PaymentUnavailableException("Payment is not available right now. Nothing was bought.");
        }
    }

    private async Task<string> ContinueAsync(Payment payment, Address address, decimal? expectedTotal)
    {
        ExpectTotal(expectedTotal, payment.Amount.Value);

        // Saved before asking for the page: this tells the request that has started the payment that somebody still wants it.
        payment.ChangeAddress(address);
        await paymentRepository.SaveAsync(payment);

        return await provider.StartAsync(payment.Id, payment.Amount.Value, payment.EndsAt);
    }

    private static void ExpectTotal(decimal? expected, decimal total)
    {
        if (expected is not null && expected != total)
        {
            throw new BusinessRuleException("The total has changed. Nothing was bought. Check the new total and try again.");
        }
    }
}
