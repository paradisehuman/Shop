namespace Shop.Domain.Events.Basket;

/// <summary>The basket was inactive for too long, so its stock is back on sale. The items are still in the basket.</summary>
public class BasketItemsReleasedEvent : DomainEvent
{
    public Entities.Basket Basket { get; }

    public BasketItemsReleasedEvent(Entities.Basket basket)
    {
        Basket = basket;
    }
}
