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

[GraphQLName("Order")]
public record OrderView(
    Guid Id,
    Guid CustomerId,
    DateTimeOffset CreatedAt,
    decimal TotalPrice,
    IReadOnlyList<OrderItemView> Items)
{
    internal static OrderView From(Order order) => new(order.Id, order.CustomerId, order.CreatedAt, order.TotalPrice.Value,
        order.Items.Select(i => new OrderItemView(i.ProductId, i.ProductTitle, i.UnitPrice.Value, i.Quantity)).ToList());
}
