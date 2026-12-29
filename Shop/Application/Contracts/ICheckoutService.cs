using Shop.Domain.ValueObjects;

namespace Shop.Application.Contracts;

public interface ICheckoutService
{
    /// <summary>
    /// Locks the basket and starts a payment, or continues the one that this basket already has. The order follows when it
    /// is paid. With an expected total, nothing happens if the total is different, because a price or a discount has changed.
    /// </summary>
    /// <returns>The address of the payment page, or null if the order costs nothing and is already created.</returns>
    Task<string?> CheckoutAsync(Guid basketId, Guid customerId, Address address, decimal? expectedTotal = null);
}
