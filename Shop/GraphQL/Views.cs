using System.Linq.Expressions;
using Shop.Domain.Entities;
using Shop.Domain.Enums;

namespace Shop.GraphQL;

// What GraphQL clients see. Entities are not exposed, so domain events and other internals stay out of the schema.

[GraphQLName("Account")]
public record AccountView(string FirstName, string Email, bool EmailConfirmed, bool IsAdmin);

[GraphQLName("Product")]
public record ProductView(Guid Id, string Title, string Description, string Picture, decimal Price, int Stock, bool IsOnSale)
{
    /// <summary>For database queries, so only these columns are read.</summary>
    internal static readonly Expression<Func<Product, ProductView>> Projection = p =>
        new ProductView(p.Id, p.Title, p.Description, p.Picture, p.Price.Value, p.Stock.Quantity, p.IsOnSale);

    internal static readonly Func<Product, ProductView> From = Projection.Compile();
}

[GraphQLName("Discount")]
public record DiscountView(string Title, [property: GraphQLDescription("A fraction: 0.05 is 5% off.")] decimal Value)
{
    internal static DiscountView From(Discount discount) => new(discount.Title, discount.Value);
}

[GraphQLName("BasketItem")]
public record BasketItemView(
    ProductView Product,
    [property: GraphQLDescription("Held while the item is reserved. After that, the product's price.")] decimal UnitPrice,
    int Quantity,
    [property: GraphQLDescription("False if the basket was inactive for too long. Checkout reserves the item again if there is enough stock.")]
    bool IsReserved);

[GraphQLName("Basket")]
public record BasketView(
    Guid Id,
    Guid CustomerId,
    BasketStatus Status,
    IReadOnlyList<BasketItemView> Items,
    [property: GraphQLDescription("Set at checkout, if the customer had a discount.")] DiscountView? Discount,
    [property: GraphQLDescription("The price after the discount.")] decimal TotalPrice)
{
    internal static BasketView From(Basket basket) => new(basket.Id, basket.CustomerId, basket.Status,
        basket.Items.Select(i => new BasketItemView(ProductView.From(i.Product), i.UnitPrice.Value, i.Quantity, i.IsReserved)).ToList(),
        basket.Discount is null ? null : DiscountView.From(basket.Discount),
        basket.TotalPrice.Value);
}

[GraphQLName("OrderItem")]
public record OrderItemView(Guid ProductId, string ProductTitle, decimal UnitPrice, int Quantity);

[GraphQLName("Address")]
public record AddressView(string Name, string Street, string PostalCode, string City, string Country);

[GraphQLName("Order")]
public record OrderView(
    Guid Id,
    Guid CustomerId,
    DateTimeOffset CreatedAt,
    decimal TotalPrice,
    [property: GraphQLDescription("Null for orders from before the shop asked for it.")] AddressView? Address,
    [property: GraphQLDescription("An order without this and without cancelledAt is being prepared.")] DateTimeOffset? ShippedAt,
    DateTimeOffset? CancelledAt,
    [property: GraphQLDescription("If not, cancelling the order takes back the discount for the next purchase.")] bool UsedDiscount,
    IReadOnlyList<OrderItemView> Items)
{
    /// <summary>For database queries, so only these columns are read.</summary>
    internal static readonly Expression<Func<Order, OrderView>> Projection = o => new OrderView(
        o.Id, o.CustomerId, o.CreatedAt, o.TotalPrice.Value,
        o.Address == null
            ? null
            : new AddressView(o.Address.Name, o.Address.Street, o.Address.PostalCode, o.Address.City, o.Address.Country),
        o.ShippedAt, o.CancelledAt, o.UsedDiscount,
        o.Items.Select(i => new OrderItemView(i.ProductId, i.ProductTitle, i.UnitPrice.Value, i.Quantity)).ToList());

    internal static readonly Func<Order, OrderView> From = Projection.Compile();
}
