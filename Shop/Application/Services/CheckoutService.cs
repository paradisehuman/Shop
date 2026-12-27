using Shop.Domain.Exceptions;
using Shop.Application.Contracts;
using Shop.Domain.Enums;

namespace Shop.Application.Services;

public class CheckoutService(IBasketService basketService, IOrderService orderService) : ICheckoutService
{
    public async Task CheckoutAsync(Guid basketId, Guid customerId)
    {
        var basket = basketService.GetBasket(basketId);

        if (basket == null) throw new NotFoundException("Basket not found.");

        if (basket.CustomerId != customerId)
        {
            throw new BusinessRuleException("The basket belongs to another customer.");
        }

        if (basket.Status != BasketStatus.Active || basket.Items.Count == 0)
        {
            throw new BusinessRuleException("Cannot check out an empty or completed basket.");
        }

        basketService.ReserveItems(basketId);
        basketService.ApplyDiscountToBasket(basketId, customerId);

        var finalPrice = basket.TotalPrice;

        // CompletePurchase saves the order, the basket, the stock and both discounts in one transaction.
        orderService.CreateOrder(basket, finalPrice);
        await basketService.CompletePurchase(basketId, customerId);
    }
}