using Shop.Domain.Entities;

namespace Shop.Application.Contracts;

/// <summary>With a customer ID, someone else's basket is reported as not found, like an unknown one.</summary>
public interface IBasketService
{
    Task<Guid> CreateBasketAsync(Guid customerId);
    Task AddItemToBasketAsync(Guid basketId, Guid customerId, Guid productId, int quantity);
    /// <summary>Sets how many of an item are in the basket. Sending the same number again changes nothing.</summary>
    Task ChangeQuantityAsync(Guid basketId, Guid customerId, Guid productId, int quantity);
    Task RemoveItemFromBasketAsync(Guid basketId, Guid customerId, Guid productId);
    /// <summary>
    /// Takes the stock of released items again, or throws if some are short.
    /// Like ApplyDiscountToBasket, it leaves saving to CompletePurchase.
    /// </summary>
    void ReserveItems(Guid basketId, Guid customerId);
    /// <summary>Changes the basket without saving it. CompletePurchase saves everything together.</summary>
    void ApplyDiscountToBasket(Guid basketId, Guid customerId);
    Task CompletePurchase(Guid basketId, Guid customerId);
    /// <summary>
    /// Puts the basket's stock back on sale and keeps its items.
    /// Does nothing if the basket was bought, or changed since the given time.
    /// </summary>
    Task ReleaseInactiveBasketAsync(Guid basketId, DateTimeOffset inactiveSince);
    Basket GetBasket(Guid basketId, Guid customerId);
    /// <summary>The basket the customer is filling, on whichever device they started it. Null if there is none.</summary>
    Basket? GetOpenBasket(Guid customerId);
    decimal GetBasketTotalPrice(Guid basketId, Guid customerId);
    decimal GetAllDiscountPrices();
}