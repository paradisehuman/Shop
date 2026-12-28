using Shop.Domain.Exceptions;
using Shop.Application.Contracts;
using Shop.Domain.Enums;
using Shop.Domain.ValueObjects;

namespace Shop.Application.Services;

public class CheckoutService(IBasketService basketService, IOrderService orderService) : ICheckoutService
{
    public async Task CheckoutAsync(Guid basketId, Guid customerId, Address address, decimal? expectedTotal = null)
    {
        var basket = basketService.GetBasket(basketId, customerId);

        if (basket.Status != BasketStatus.Active || basket.Items.Count == 0)
        {
            throw new BusinessRuleException("Cannot check out an empty or completed basket.");
        }

        basketService.ReserveItems(basketId, customerId);
        basketService.ApplyDiscountToBasket(basketId, customerId);

        var finalPrice = basket.TotalPrice;

        // The order is stored in whole cents, rounded like this.
        if (expectedTotal is not null && expectedTotal != Math.Round(finalPrice.Value, 2, MidpointRounding.AwayFromZero))
        {
            throw new BusinessRuleException("The total has changed. Nothing was bought. Check the new total and try again.");
        }

        // CompletePurchase saves the order, the basket, the stock and both discounts in one transaction.
        orderService.CreateOrder(basket, finalPrice, address);
        await basketService.CompletePurchase(basketId, customerId);
    }
}