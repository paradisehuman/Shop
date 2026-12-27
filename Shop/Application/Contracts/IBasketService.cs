using Shop.Domain.Entities;

namespace Shop.Application.Contracts;

public interface IBasketService
{
    Task<Guid> CreateBasketAsync(Guid customerId);
    Task AddItemToBasketAsync(Guid basketId, Guid productId, int quantity);
    Task RemoveItemFromBasketAsync(Guid basketId, Guid productId);
    /// <summary>
    /// Takes the stock of released items again, or throws if some are short.
    /// Like ApplyDiscountToBasket, it leaves saving to CompletePurchase.
    /// </summary>
    void ReserveItems(Guid basketId);
    /// <summary>Changes the basket without saving it. CompletePurchase saves everything together.</summary>
    void ApplyDiscountToBasket(Guid basketId, Guid customerId);
    Task CompletePurchase(Guid basketId, Guid customerId);
    /// <summary>
    /// Puts the basket's stock back on sale and keeps its items.
    /// Does nothing if the basket was bought, or changed since the given time.
    /// </summary>
    Task ReleaseInactiveBasketAsync(Guid basketId, DateTimeOffset inactiveSince);
    Basket? GetBasket(Guid basketId);
    decimal GetBasketTotalPrice(Guid basketId);
    decimal GetAllDiscountPrices();
}