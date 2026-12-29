namespace Shop.Domain.Events.Product;

/// <summary>Customers can buy a product again: it is on sale and has stock, and one of the two was missing before.</summary>
public class ProductAvailableEvent(Guid productId) : DomainEvent
{
    public Guid ProductId { get; } = productId;
}
