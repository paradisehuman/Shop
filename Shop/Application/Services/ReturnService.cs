using Shop.Application.Contracts;
using Shop.Domain.Contracts;
using Shop.Domain.Entities;
using Shop.Domain.Exceptions;

namespace Shop.Application.Services;

public class ReturnService(
    IOrderRepository orderRepository,
    IProductRepository productRepository,
    IDiscountRepository discountRepository)
    : IReturnService
{
    public async Task<Guid> RegisterAsync(Guid orderId, Guid customerId, IEnumerable<(Guid ProductId, int Quantity)> items)
    {
        var order = await FindAsync(orderId, customerId);
        var orderReturn = order.RegisterReturn(items, DateTimeOffset.UtcNow);
        await orderRepository.SaveAsync(order);
        return orderReturn.Id;
    }

    public async Task WithdrawAsync(Guid orderId, Guid customerId, Guid returnId)
    {
        var order = await FindAsync(orderId, customerId);
        order.WithdrawReturn(returnId);
        await orderRepository.SaveAsync(order);
    }

    public async Task CloseAsync(Guid orderId, Guid returnId)
    {
        var order = await FindAsync(orderId);
        order.CloseReturn(returnId, DateTimeOffset.UtcNow);
        await orderRepository.SaveAsync(order);
    }

    public async Task ReceiveAsync(Guid orderId, Guid returnId, IReadOnlyDictionary<Guid, int> sellable)
    {
        var order = await FindAsync(orderId);
        order.ReceiveReturn(returnId, sellable, DateTimeOffset.UtcNow);

        // Products are never deleted, and one that is off sale gets its stock back too.
        foreach (var (productId, quantity) in sellable.Where(s => s.Value > 0)) productRepository.GetById(productId)!.ReturnStock(quantity);

        // Like after cancelling. Until then the customer keeps it, because one small item gives the same discount.
        if (order is { IsReturned: true, UsedDiscount: false }) discountRepository.GetActiveByCustomerId(order.CustomerId)?.TakeBack();

        // Saves the return, the stock and the discount together. A background job then sends the money back.
        await orderRepository.SaveAsync(order);
    }

    /// <param name="customerId">Null for the admin, who can change any order.</param>
    private async Task<Order> FindAsync(Guid id, Guid? customerId = null)
    {
        var order = await orderRepository.FindAsync(id);
        if (order == null || (customerId != null && order.CustomerId != customerId)) throw new NotFoundException("Order not found.");

        return order;
    }
}
