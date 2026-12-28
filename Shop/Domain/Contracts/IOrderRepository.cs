using Shop.Domain.Entities;

namespace Shop.Domain.Contracts;

public interface IOrderRepository
{
    /// <summary>Adds the order to the current unit of work. It is saved together with the completed basket.</summary>
    void Add(Order order);
    Task<Order?> GetByIdAsync(Guid id);
    /// <summary>For changing the order. SaveAsync stores the change.</summary>
    Task<Order?> FindAsync(Guid id);
    Task SaveAsync(Order order);
    /// <summary>The newest order comes first.</summary>
    Task<List<Order>> GetByCustomerIdAsync(Guid customerId);
    /// <summary>What all orders that are not cancelled together cost less than the full price of their items.</summary>
    Task<decimal> GetDiscountTotalAsync();
}
