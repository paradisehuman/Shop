using Shop.Application.Contracts;
using Shop.Domain.Contracts;
using Shop.Domain.Entities;
using Shop.Domain.Exceptions;
using Shop.Domain.ValueObjects;

namespace Shop.Application.Services;

public class OrderService(
    IOrderRepository orderRepository,
    ICustomerRepository customerRepository,
    IProductRepository productRepository,
    IDiscountRepository discountRepository)
    : IOrderService
{
    public void CreateOrder(Basket? basket, Price? finalPrice, Address address)
    {
        if (basket == null)
        {
            throw new ArgumentException("Basket not found.");
        }
        
        if (finalPrice == null)
        {
            throw new ArgumentException("FinalPrice is Null.");
        }
        
        var order = new Order(basket.CustomerId, basket.Items, finalPrice, address, usedDiscount: basket.Discount != null);

        orderRepository.Add(order);
    }

    public async Task<Order> GetOrderAsync(Guid id, Guid customerId)
    {
        var order = await orderRepository.GetByIdAsync(id);
        if (order == null || order.CustomerId != customerId) throw new NotFoundException("Order not found.");

        return order;
    }

    public async Task<List<Order>> GetCustomerOrdersAsync(Guid customerId)
    {
        if (!await customerRepository.ExistsAsync(customerId)) throw new NotFoundException("Customer not found.");

        return await orderRepository.GetByCustomerIdAsync(customerId);
    }

    public async Task ShipAsync(Guid id)
    {
        var order = await orderRepository.FindAsync(id) ?? throw new NotFoundException("Order not found.");
        order.Ship();
        await orderRepository.SaveAsync(order);
    }

    public async Task CancelAsync(Guid id, Guid? customerId)
    {
        var order = await orderRepository.FindAsync(id);
        if (order == null || (customerId != null && order.CustomerId != customerId)) throw new NotFoundException("Order not found.");

        order.Cancel();

        // Products are never deleted, and one that is off sale gets its stock back too.
        foreach (var item in order.Items) productRepository.GetById(item.ProductId)!.Stock.IncreaseStock(item.Quantity);

        // Every purchase gives one discount. If this one also used one, the waiting discount takes its place.
        if (!order.UsedDiscount) discountRepository.GetActiveByCustomerId(order.CustomerId)?.TakeBack();

        // Saves the order, the stock and the discount together.
        await orderRepository.SaveAsync(order);
    }

    public Task<decimal> GetDiscountTotalAsync()
    {
        return orderRepository.GetDiscountTotalAsync();
    }
}