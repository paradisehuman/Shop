namespace Shop.Domain.Entities;

/// <summary>A customer waits for a product. It is deleted when the email about it is written.</summary>
public class StockReminder(Guid productId, Guid customerId)
{
    public Guid ProductId { get; private set; } = productId;
    public Guid CustomerId { get; private set; } = customerId;
}
