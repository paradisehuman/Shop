using Shop.Domain.Contracts;
using Shop.Domain.Events;
using Shop.Domain.Events.Order;
using Shop.Domain.Exceptions;
using Shop.Domain.ValueObjects;

namespace Shop.Domain.Entities;

public class Order : IAggregateRoot, IHasDomainEvents
{
    public Guid Id { get; private set; }
    public Guid CustomerId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public List<OrderItem> Items { get; private set; } = [];
    public Price TotalPrice { get; private set; }

    /// <summary>Null for orders from before the shop asked for it. Those count as shipped.</summary>
    public Address? Address { get; private set; }

    /// <summary>Kept because the prices can't always tell: 5% of a few cents rounds to nothing.</summary>
    public bool UsedDiscount { get; private set; }

    /// <summary>Null for orders from before the shop took payments, and for those that cost nothing.</summary>
    public Payment? Payment { get; private set; }

    /// <summary>An order is being prepared until it is either shipped or cancelled.</summary>
    public DateTimeOffset? ShippedAt { get; private set; }
    public DateTimeOffset? CancelledAt { get; private set; }

    private readonly List<DomainEvent> _domainEvents = [];

    private Order()
    {
    }

    public Order(Guid customerId, IEnumerable<BasketItem> items, Price totalPrice, Address address,
        bool usedDiscount = false, Payment? payment = null)
    {
        // Set here because OrderCreatedEvent copies the id before the order is saved.
        Id = Guid.NewGuid();
        CustomerId = customerId;
        CreatedAt = DateTimeOffset.UtcNow;
        Items = items.Select(item => new OrderItem(item)).ToList();
        TotalPrice = totalPrice;
        Address = address;
        UsedDiscount = usedDiscount;
        Payment = payment;
        _domainEvents.Add(new OrderCreatedEvent(this));
    }

    /// <summary>The order has left the shop. This can't be undone, because the customer gets an email.</summary>
    public void Ship()
    {
        if (ShippedAt is not null) throw new BusinessRuleException("This order is already shipped.");
        if (CancelledAt is not null) throw new BusinessRuleException("This order is cancelled.");

        ShippedAt = DateTimeOffset.UtcNow;
        _domainEvents.Add(new OrderShippedEvent(this));
    }

    /// <summary>
    /// The money goes back too, so the payment must be loaded. The caller has to return the stock, and the discount that this
    /// purchase gave.
    /// </summary>
    public void Cancel()
    {
        if (CancelledAt is not null) throw new BusinessRuleException("This order is already cancelled.");
        if (ShippedAt is not null) throw new BusinessRuleException("This order is already shipped and can't be cancelled.");

        CancelledAt = DateTimeOffset.UtcNow;
        Payment?.ReturnForCancelledOrder();
        _domainEvents.Add(new OrderCancelledEvent(this));
    }

    public IReadOnlyCollection<DomainEvent> DomainEvents => _domainEvents.AsReadOnly();

    public void ClearDomainEvents()
    {
        _domainEvents.Clear();
    }
}