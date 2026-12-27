using Shop.Domain.Entities;

namespace Shop.Controllers;

public record OrderItemResponse(Guid ProductId, string ProductTitle, decimal UnitPrice, int Quantity);

public record OrderResponse(
    Guid Id,
    Guid CustomerId,
    DateTimeOffset CreatedAt,
    decimal TotalPrice,
    IReadOnlyList<OrderItemResponse> Items)
{
    public static OrderResponse From(Order order) => new(order.Id, order.CustomerId, order.CreatedAt, order.TotalPrice.Value,
        order.Items.Select(i => new OrderItemResponse(i.ProductId, i.ProductTitle, i.UnitPrice.Value, i.Quantity)).ToList());
}
