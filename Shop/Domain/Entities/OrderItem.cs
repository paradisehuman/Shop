using Shop.Domain.ValueObjects;

namespace Shop.Domain.Entities;

/// <summary>Copy of a basket item at checkout, so later product changes don't alter the order.</summary>
public class OrderItem
{
    public Guid Id { get; private set; }
    public Guid ProductId { get; private set; }
    public string ProductTitle { get; private set; }
    public Price UnitPrice { get; private set; }
    public int Quantity { get; private set; }

    private OrderItem()
    {
    }

    public OrderItem(BasketItem item)
    {
        ProductId = item.Product.Id;
        ProductTitle = item.Product.Title;
        UnitPrice = new Price(item.UnitPrice.Value);
        Quantity = item.Quantity;
    }
}
