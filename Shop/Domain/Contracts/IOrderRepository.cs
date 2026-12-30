using Shop.Domain.Entities;

namespace Shop.Domain.Contracts;

public interface IOrderRepository
{
    /// <summary>Adds the order to the current unit of work. It is saved together with the completed basket.</summary>
    void Add(Order order);
    Task<Order?> GetByIdAsync(Guid id);
    /// <summary>For changing the order or its returns. SaveAsync stores the change.</summary>
    Task<Order?> FindAsync(Guid id);
    /// <summary>Always writes the order too, so that of two requests that change its returns only one succeeds.</summary>
    Task SaveAsync(Order order);
    /// <summary>The newest order comes first.</summary>
    Task<List<Order>> GetByCustomerIdAsync(Guid customerId);
    /// <summary>
    /// What all orders together cost less than the full price of their items, without cancelled orders and returned items.
    /// </summary>
    Task<decimal> GetDiscountTotalAsync();
}
