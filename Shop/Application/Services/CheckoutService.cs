using Shop.Domain.Exceptions;
using Shop.Application.Contracts;
using Shop.Domain.Enums;

namespace Shop.Application.Services;

public class CheckoutService(IBasketService basketService, IOrderService orderService) : ICheckoutService
{
    public async Task CheckoutAsync(Guid basketId, Guid customerId)
    {
        var basket = basketService.GetBasket(basketId, customerId);

        if (basket.Status != BasketStatus.Active || basket.Items.Count == 0)
        {
            throw new BusinessRuleException("Cannot check out an empty or completed basket.");
        }

        basketService.ReserveItems(basketId, customerId);
        basketService.ApplyDiscountToBasket(basketId, customerId);

        var finalPrice = basket.TotalPrice;

        // CompletePurchase saves the order, the basket, the stock and both discounts in one transaction.
        orderService.CreateOrder(basket, finalPrice);
        await basketService.CompletePurchase(basketId, customerId);
    }
}