using Shop.Application.Contracts;
using Shop.Domain.Contracts;
using Shop.Domain.Entities;
using Shop.Domain.Enums;
using Shop.Domain.ValueObjects;

namespace Shop.Application.Services;

public class PurchaseService(IOrderRepository orderRepository, IDiscountService discountService) : IPurchaseService
{
    public void Complete(Basket basket, Price total, Address address, Payment? payment)
    {
        basket.CompletePurchase();

        var discount = basket.Discount;
        orderRepository.Add(new Order(basket.CustomerId, basket.Items, total, address, usedDiscount: discount != null, payment));

        // The customer may have cancelled the order that gave the discount, while paying for this one. Then this order keeps
        // its price and gives no new discount, as if it had been bought first and the other one cancelled afterwards.
        if (discount is { Status: not DiscountStatus.Active }) return;

        discount?.MarkAsUsed();
        discountService.ApplyDiscountForNextPurchase(basket.CustomerId);
    }
}
