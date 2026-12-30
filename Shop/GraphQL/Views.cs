using System.Linq.Expressions;
using Shop.Application.Contracts;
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

[GraphQLName("Payment")]
public record PaymentView(
    Guid Id,
    PaymentStatus Status,
    decimal Amount,
    [property: GraphQLDescription("Null as soon as the order has it, or there will be none.")] AddressView? Address)
{
    internal static PaymentView From(Payment payment) => new(payment.Id, payment.Status, payment.Amount.Value,
        payment.Address is { } to ? new AddressView(to.Name, to.Street, to.PostalCode, to.City, to.Country) : null);

    /// <summary>Asks the database only if somebody wants to know.</summary>
    [GraphQLDescription("Tells money that goes back because the order was cancelled apart from a payment that gave no order.")]
    public Task<bool> GetHasOrderAsync(IPaymentService paymentService) => paymentService.HasOrderAsync(Id);
}

[GraphQLName("OrderPayment")]
public record OrderPaymentView(PaymentStatus Status, decimal Amount);

[GraphQLName("ReturnItem")]
public record ReturnItemView(Guid ProductId, string ProductTitle, int Quantity);

[GraphQLName("OrderReturn")]
public record OrderReturnView(
    Guid Id,
    DateTimeOffset CreatedAt,
    ReturnStatus Status,
    [property: GraphQLDescription("What was paid for its items. The customer gets it back, but no money moves if the order has no payment. Until it arrives, another return that arrives first can change it by a cent.")]
    decimal Amount,
    IReadOnlyList<ReturnItemView> Items);

[GraphQLName("ReturnToReceive")]
public record ReturnToReceiveView(Guid Id, Guid OrderId, DateTimeOffset CreatedAt, IReadOnlyList<ReturnItemView> Items)
{
    /// <summary>For database queries, so only these columns are read.</summary>
    internal static readonly Expression<Func<OrderReturn, ReturnToReceiveView>> Projection = r => new ReturnToReceiveView(
        r.Id, r.OrderId, r.CreatedAt, r.Items.Select(i => new ReturnItemView(i.ProductId, i.ProductTitle, i.Quantity)).ToList());
}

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
    [property: GraphQLDescription("Null for orders that cost nothing, and for those from before the shop took payments.")] OrderPaymentView? Payment,
    IReadOnlyList<OrderItemView> Items)
{
    [GraphQLDescription("The last moment to register a return. Null for an order that is not shipped.")]
    public DateTimeOffset? ReturnableUntil { get; init; }

    [GraphQLDescription("The oldest first.")]
    public IReadOnlyList<OrderReturnView> Returns { get; init; } = [];

    /// <summary>
    /// For database queries, so only these columns are read. It leaves out what belongs to returns, because a database can't
    /// calculate their amounts. So use it only for orders that are not shipped, which have none.
    /// </summary>
    internal static readonly Expression<Func<Order, OrderView>> Projection = o => new OrderView(
        o.Id, o.CustomerId, o.CreatedAt, o.TotalPrice.Value,
        o.Address == null
            ? null
            : new AddressView(o.Address.Name, o.Address.Street, o.Address.PostalCode, o.Address.City, o.Address.Country),
        o.ShippedAt, o.CancelledAt, o.UsedDiscount,
        o.Payment == null ? null : new OrderPaymentView(o.Payment.Status, o.Payment.Amount.Value),
        o.Items.Select(i => new OrderItemView(i.ProductId, i.ProductTitle, i.UnitPrice.Value, i.Quantity)).ToList());

    private static readonly Func<Order, OrderView> WithoutReturns = Projection.Compile();

    internal static OrderView From(Order order) => WithoutReturns(order) with
    {
        ReturnableUntil = order.ReturnableUntil,
        Returns = order.Returns.Select(r => new OrderReturnView(r.Id, r.CreatedAt, r.Status, order.AmountFor(r),
            r.Items.Select(i => new ReturnItemView(i.ProductId, i.ProductTitle, i.Quantity)).ToList())).ToList()
    };
}
