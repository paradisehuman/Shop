using Shop.Application.Contracts;
using Shop.Domain.Contracts;
using Shop.Domain.Entities;
using Shop.Domain.Exceptions;
using Shop.Domain.ValueObjects;

namespace Shop.Application.Services;

public class OrderService(IOrderRepository orderRepository, ICustomerRepository customerRepository) : IOrderService
{
    public void CreateOrder(Basket? basket, Price? finalPrice)
    {
        if (basket == null)
        {
            throw new ArgumentException("Basket not found.");
        }
        
        if (finalPrice == null)
        {
            throw new ArgumentException("FinalPrice is Null.");
        }
        
        var order = new Order(basket.CustomerId, basket.Items, finalPrice);

        orderRepository.Add(order);
    }

    public async Task<Order> GetOrderAsync(Guid id)
    {
        return await orderRepository.GetByIdAsync(id) ?? throw new NotFoundException("Order not found.");
    }

    public async Task<List<Order>> GetCustomerOrdersAsync(Guid customerId)
    {
        if (!await customerRepository.ExistsAsync(customerId)) throw new NotFoundException("Customer not found.");

        return await orderRepository.GetByCustomerIdAsync(customerId);
    }
}