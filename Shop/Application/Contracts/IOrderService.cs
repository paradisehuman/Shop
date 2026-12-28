using Shop.Domain.Entities;
using Shop.Domain.ValueObjects;

namespace Shop.Application.Contracts;

public interface IOrderService
{
    void CreateOrder(Basket? basket, Price? finalPrice, Address address);
    /// <summary>Someone else's order is reported as not found, like an unknown one.</summary>
    Task<Order> GetOrderAsync(Guid id, Guid customerId);
    Task<List<Order>> GetCustomerOrdersAsync(Guid customerId);
    /// <summary>For the admin: marks an order as shipped.</summary>
    Task ShipAsync(Guid id);
    /// <summary>What all customers together have saved through discounts.</summary>
    Task<decimal> GetDiscountTotalAsync();
}