using Shop.Domain.Entities;
using Shop.Domain.ValueObjects;

namespace Shop.Controllers;

public record OrderItemResponse(Guid ProductId, string ProductTitle, decimal UnitPrice, int Quantity);

public record AddressResponse(string Name, string Street, string PostalCode, string City, string Country)
{
    public static AddressResponse From(Address address) =>
        new(address.Name, address.Street, address.PostalCode, address.City, address.Country);
}

public record OrderResponse(
    Guid Id,
    Guid CustomerId,
    DateTimeOffset CreatedAt,
    decimal TotalPrice,
    AddressResponse? Address,
    DateTimeOffset? ShippedAt,
    DateTimeOffset? CancelledAt,
    IReadOnlyList<OrderItemResponse> Items)
{
    public static OrderResponse From(Order order) => new(order.Id, order.CustomerId, order.CreatedAt, order.TotalPrice.Value,
        order.Address is null ? null : AddressResponse.From(order.Address), order.ShippedAt, order.CancelledAt,
        order.Items.Select(i => new OrderItemResponse(i.ProductId, i.ProductTitle, i.UnitPrice.Value, i.Quantity)).ToList());
}
