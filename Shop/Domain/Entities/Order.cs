using Shop.Domain.Contracts;
using Shop.Domain.Events;
using Shop.Domain.Events.Order;
using Shop.Domain.ValueObjects;

namespace Shop.Domain.Entities;

public class Order : IAggregateRoot, IHasDomainEvents
{
    public Guid Id { get; private set; }
    public Guid CustomerId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public List<OrderItem> Items { get; private set; } = [];
    public Price TotalPrice { get; private set; }

    private readonly List<DomainEvent> _domainEvents = [];

    private Order()
    {
    }

    public Order(Guid customerId, IEnumerable<BasketItem> items, Price totalPrice)
    {
        // Set here because OrderCreatedEvent copies the id before the order is saved.
        Id = Guid.NewGuid();
        CustomerId = customerId;
        CreatedAt = DateTimeOffset.UtcNow;
        Items = items.Select(item => new OrderItem(item)).ToList();
        TotalPrice = totalPrice;
        _domainEvents.Add(new OrderCreatedEvent(this));
    }

    public IReadOnlyCollection<DomainEvent> DomainEvents => _domainEvents.AsReadOnly();

    public void ClearDomainEvents()
    {
        _domainEvents.Clear();
    }
}