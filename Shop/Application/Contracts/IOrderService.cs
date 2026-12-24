using Shop.Domain.Entities;
using Shop.Domain.ValueObjects;

namespace Shop.Application.Contracts;

public interface IOrderService
{
    void CreateOrder(Basket? basket, Price? finalPrice);
    Task<Order> GetOrderAsync(Guid id);
    Task<List<Order>> GetCustomerOrdersAsync(Guid customerId);
}