using Shop.Domain.Entities;
using Shop.Domain.ValueObjects;

namespace Shop.Application.Contracts;

public interface IPurchaseService
{
    /// <summary>
    /// Adds the order, completes the basket and settles the discount, without saving: the caller saves all of it at once.
    /// </summary>
    /// <param name="basket">Has to be locked by StartPaying.</param>
    /// <param name="total">What the customer has paid.</param>
    /// <param name="payment">Null for an order that costs nothing.</param>
    void Complete(Basket basket, Price total, Address address, Payment? payment);
}
