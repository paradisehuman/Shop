using Shop.Domain.Exceptions;
using System.Text.Json.Serialization;
using Shop.Domain.Contracts;
using Shop.Domain.Enums;
using Shop.Domain.Events;
using Shop.Domain.Events.Basket;
using Shop.Domain.ValueObjects;

namespace Shop.Domain.Entities;

public class Basket : IAggregateRoot, IHasDomainEvents
{
    [JsonInclude] // the setter is private, so event consumers would otherwise read an empty id
    public Guid Id { get; private set; }
    [JsonInclude] public List<BasketItem> Items { get; private set; } = [];
    [JsonInclude] public Guid? DiscountId { get; private set; }
    [JsonInclude] public Discount? Discount { get; private set; }
    public Guid CustomerId { get; private set; }
    [JsonInclude] public BasketStatus Status { get; private set; }

    /// <summary>When an item was last added, changed or removed. Looking at the basket does not count.</summary>
    [JsonInclude] public DateTimeOffset LastChangedAt { get; private set; }

    private readonly List<DomainEvent> _domainEvents = [];

    public Price TotalPrice
    {
        get
        {
            var total = Items.Aggregate(new Price(0),
                (sum, item) => sum.Add(item.UnitPrice.Multiply(item.Quantity)));

            if (Discount == null) return total;

            var discountAmount = total.Multiply(Discount.Value);
            total = total.Subtract(discountAmount);

            return total;
        }
    }

    // Used by EF Core, so loading a basket does not raise BasketCreatedEvent again.
    private Basket()
    {
    }

    [JsonConstructor]
    public Basket(Guid customerId)
    {
        // Set here because BasketCreatedEvent copies the id before the basket is saved.
        Id = Guid.NewGuid();
        CustomerId = customerId;
        Status = BasketStatus.Active;
        LastChangedAt = DateTimeOffset.UtcNow;
        AddDomainEvent(new BasketCreatedEvent(this));
    }

    /// <summary>Returns the item, whose stock the caller has to take.</summary>
    public BasketItem AddItem(Product product, int quantity)
    {
        ExpectActive("Cannot add items to a completed basket.");
        if (quantity <= 0)
            throw new BusinessRuleException("Quantity must be greater than zero.");
        if (!product.IsOnSale)
            throw new BusinessRuleException($"{product.Title} is no longer on sale.");

        LastChangedAt = DateTimeOffset.UtcNow;

        var basketItem = Items.FirstOrDefault(i => i.Product.Id == product.Id);
        if (basketItem != null)
        {
            basketItem.IncreaseQuantity(quantity);
        }
        else
        {
            basketItem = new BasketItem(product, quantity);
            Items.Add(basketItem);

            AddDomainEvent(new BasketItemAddedEvent(this, basketItem));
        }

        return basketItem;
    }

    /// <summary>Sets how many of an item the customer wants, and takes or returns the stock for it.</summary>
    public void ChangeQuantity(Guid productId, int quantity)
    {
        ExpectActive("Cannot change a completed basket.");
        if (quantity <= 0)
            throw new BusinessRuleException("Quantity must be greater than zero.");

        var item = Items.FirstOrDefault(i => i.Product.Id == productId);
        if (item == null) throw new NotFoundException("Item not found in the basket.");
        if (quantity == item.Quantity) return;

        if (quantity < item.Quantity) item.DecreaseQuantity(item.Quantity - quantity);
        else TakeMore(item, quantity);

        LastChangedAt = DateTimeOffset.UtcNow;
    }

    private static void TakeMore(BasketItem item, int quantity)
    {
        var product = item.Product;
        if (!product.IsOnSale)
            throw new BusinessRuleException($"{product.Title} is no longer on sale.");

        var available = product.Stock.Quantity + (item.IsReserved ? item.Quantity : 0);
        if (quantity > available)
            throw new BusinessRuleException(available == 0
                ? $"{product.Title} is sold out."
                : $"You can have at most {available} of {product.Title}.");

        var added = quantity - item.Quantity;
        item.IncreaseQuantity(added);
        if (item.IsReserved) product.Stock.ReduceStock(added);
        else item.Reserve();
    }

    public void RemoveItem(Guid productId)
    {
        ExpectActive("Cannot add items to a completed basket.");

        var item = Items.FirstOrDefault(i => i.Product.Id == productId);
        if (item != null)
        {
            Items.Remove(item);
            LastChangedAt = DateTimeOffset.UtcNow;
            AddDomainEvent(new BasketItemRemovedEvent(this, item));
        }
    }

    /// <summary>Puts the stock back on sale. The items stay, so the customer can still buy them later.</summary>
    public void ReleaseItems()
    {
        ExpectActive("Cannot release a completed basket.");
        if (!Items.Any(i => i.IsReserved)) return;

        Items.ForEach(i => i.Release());
        AddDomainEvent(new BasketItemsReleasedEvent(this));
    }

    /// <summary>Takes the stock of released items again at today's prices, for all of them or for none.</summary>
    public void ReserveItems()
    {
        var missing = Items.Where(i => !i.IsReserved && !(i.Product.IsOnSale && i.Product.Stock.IsInStock(i.Quantity)))
            .Select(i => i.Product switch
            {
                { IsOnSale: false } => $"{i.Product.Title} (no longer on sale)",
                { Stock.Quantity: 0 } => $"{i.Product.Title} (sold out)",
                _ => $"{i.Product.Title} ({i.Product.Stock.Quantity} left)"
            })
            .ToList();
        if (missing.Count > 0)
            throw new BusinessRuleException($"Not available: {string.Join(", ", missing)}. Nothing was bought.");

        Items.ForEach(i => i.Reserve());
    }

    /// <summary>Locks the basket until the customer has paid or not. The total includes the discount, but doesn't use it up.</summary>
    public void StartPaying(Discount? discount)
    {
        ExpectActive("Cannot pay for a completed basket.");

        Discount = discount;
        Status = BasketStatus.Paying;
        LastChangedAt = DateTimeOffset.UtcNow;
    }

    /// <summary>
    /// Unlocks the basket at its full price. This is no change of the basket, so its stock is held no longer than after any
    /// other checkout.
    /// </summary>
    public void StopPaying()
    {
        if (Status != BasketStatus.Paying)
            throw new BusinessRuleException("Nobody is paying for this basket.");

        Discount = null;
        Status = BasketStatus.Active;
    }

    public void CompletePurchase()
    {
        if (Status != BasketStatus.Paying)
            throw new BusinessRuleException("Only a basket that is being paid can be completed.");

        Status = BasketStatus.Completed;
        if (Discount != null) AddDomainEvent(new DiscountAppliedEvent(this, Discount));
        AddDomainEvent(new BasketCompletedEvent(this));
    }

    private void ExpectActive(string messageIfCompleted)
    {
        if (Status == BasketStatus.Paying)
            throw new BusinessRuleException("You're paying for this basket. Finish or stop paying before you change it.");
        if (Status != BasketStatus.Active)
            throw new BusinessRuleException(messageIfCompleted);
    }

    [JsonIgnore]
    public IReadOnlyCollection<DomainEvent> DomainEvents => _domainEvents.AsReadOnly();

    protected void AddDomainEvent(DomainEvent domainEvent)
    {
        _domainEvents.Add(domainEvent);
    }

    public void ClearDomainEvents()
    {
        _domainEvents.Clear();
    }
}