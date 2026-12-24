using Shop.Domain.Entities;

namespace Shop.Application.Contracts;

public interface IBasketService
{
    Task<Guid> CreateBasketAsync(Guid customerId);
    Task AddItemToBasketAsync(Guid basketId, Guid productId, int quantity);
    Task RemoveItemFromBasketAsync(Guid basketId, Guid productId);
    /// <summary>Changes the basket without saving it. CompletePurchase saves everything together.</summary>
    void ApplyDiscountToBasket(Guid basketId, Guid customerId);
    Task CompletePurchase(Guid basketId, Guid customerId);
    Basket? GetBasket(Guid basketId);
    decimal GetBasketTotalPrice(Guid basketId);
    decimal GetAllDiscountPrices();
}