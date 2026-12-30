using Shop.Domain.Enums;
using Shop.Domain.Exceptions;
using Shop.Domain.ValueObjects;

namespace Shop.Domain.Entities;

/// <summary>
/// Items of a shipped order that the customer sends back. Only the order changes it, because only the order knows what was
/// bought and what else was returned. The exception is the refund, which nothing else depends on.
/// </summary>
public class OrderReturn
{
    /// <summary>The provider knows the refund by this ID.</summary>
    public Guid Id { get; private set; }
    public Guid OrderId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public List<ReturnItem> Items { get; private set; } = [];
    public ReturnStatus Status { get; private set; }

    /// <summary>Also since when the money has to go back.</summary>
    public DateTimeOffset? ArrivedAt { get; private set; }

    /// <summary>Gives the customer time to register what the shop did not get.</summary>
    public DateTimeOffset? ClosedAt { get; private set; }

    /// <summary>
    /// What was paid for the items. Known once they have arrived, and kept also if there was no payment, or the total of all
    /// discounts would be wrong.
    /// </summary>
    public Price? Amount { get; private set; }

    /// <summary>When to ask the provider for the refund. Null if there is nothing to ask for.</summary>
    public DateTimeOffset? NextTryOn { get; private set; }

    /// <summary>These items are on their way back or here, so nobody can return them again.</summary>
    internal bool Counts => Status is not (ReturnStatus.Withdrawn or ReturnStatus.Closed);

    internal decimal Value => Items.Sum(i => i.UnitPrice.Value * i.Quantity);

    private OrderReturn()
    {
    }

    internal OrderReturn(Guid orderId, IEnumerable<ReturnItem> items, DateTimeOffset now)
    {
        // Set here because ReturnRegisteredEvent copies the id.
        Id = Guid.NewGuid();
        OrderId = orderId;
        CreatedAt = now;
        Items = items.ToList();
        Status = ReturnStatus.Expected;
    }

    internal void Withdraw()
    {
        ExpectParcel();
        Status = ReturnStatus.Withdrawn;
    }

    internal void Close(DateTimeOffset now)
    {
        ExpectParcel();
        Status = ReturnStatus.Closed;
        ClosedAt = now;
    }

    /// <param name="sellable">How many of each product can be sold again. The caller puts them back into stock.</param>
    internal void Receive(IReadOnlyDictionary<Guid, int> sellable, decimal amount, bool isPaid, DateTimeOffset now)
    {
        ExpectParcel();
        if (sellable.Any(s => s.Value < 0 || s.Value > (Items.Find(i => i.ProductId == s.Key)?.Quantity ?? -1)))
            throw new BusinessRuleException("Check how many items can be sold again.");

        ArrivedAt = now;
        Amount = new Price(amount);
        // The provider refuses a refund of nothing, and would be asked for it for ever.
        if (!isPaid || amount == 0)
        {
            Status = ReturnStatus.Arrived;
            return;
        }

        Status = ReturnStatus.Refunding;
        NextTryOn = now;
    }

    public void TryRefundLater(DateTimeOffset now)
    {
        ExpectRefund();
        NextTryOn = RetryWait.NextTry(ArrivedAt!.Value, now);
    }

    public void ConfirmRefunded()
    {
        ExpectRefund();
        Status = ReturnStatus.Refunded;
        NextTryOn = null;
    }

    private void ExpectParcel()
    {
        if (Status != ReturnStatus.Expected) throw new BusinessRuleException("This return is no longer expected.");
    }

    /// <summary>A mistake in the code and not the customer's, so this is no BusinessRuleException.</summary>
    private void ExpectRefund()
    {
        if (Status != ReturnStatus.Refunding) throw new InvalidOperationException($"Return {Id} is {Status}.");
    }
}

/// <summary>Copy of the order item, with the number that comes back.</summary>
public class ReturnItem
{
    public Guid Id { get; private set; }
    public Guid ProductId { get; private set; }
    public string ProductTitle { get; private set; } = null!;
    public Price UnitPrice { get; private set; } = null!;
    public int Quantity { get; private set; }

    private ReturnItem()
    {
    }

    internal ReturnItem(OrderItem item, int quantity)
    {
        ProductId = item.ProductId;
        ProductTitle = item.ProductTitle;
        UnitPrice = new Price(item.UnitPrice.Value);
        Quantity = quantity;
    }
}
