using Shop.Domain.Entities;

namespace Shop.Domain.Contracts;

public interface IOrderRepository
{
    /// <summary>Adds the order to the current unit of work. It is saved together with the completed basket.</summary>
    void Add(Order order);
    Task<Order?> GetByIdAsync(Guid id);
    /// <summary>The newest order comes first.</summary>
    Task<List<Order>> GetByCustomerIdAsync(Guid customerId);
    /// <summary>What all orders together cost less than the full price of their items.</summary>
    Task<decimal> GetDiscountTotalAsync();
}
