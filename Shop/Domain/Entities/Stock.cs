using System.Text.Json.Serialization;
using Shop.Domain.Contracts;
using Shop.Domain.Exceptions;
using Shop.Domain.Events;
using Shop.Domain.Events.Product;
using Shop.Domain.Events.Stock;

namespace Shop.Domain.Entities;

public class Stock : IHasDomainEvents
{
    public int Quantity { get; private set; }
    
    private Stock()
    {
    }

    public Stock(int quantity)
    {
        if (quantity < 0) throw new BusinessRuleException("Stock cannot be negative.");
        Quantity = quantity;
    }

    public void IncreaseStock(int quantity)
    {
        if (quantity <= 0)
        {
            throw new BusinessRuleException("Quantity must be greater than zero.");
        }

        Quantity += quantity;

        AddDomainEvent(new ProductStockUpdatedEvent(quantity));
    }

    public void ReduceStock(int quantity)
    {
        if (quantity <= 0)
        {
            throw new BusinessRuleException("Quantity must be greater than zero.");
        }

        if (Quantity < quantity)
        {
            throw new BusinessRuleException("Insufficient stock.");
        }

        Quantity -= quantity;

        AddDomainEvent(new ProductStockUpdatedEvent(-quantity));
    }

    public bool IsInStock(int quantity)
    {
        return Quantity >= quantity;
    }
    
    private readonly List<DomainEvent> _domainEvents = [];
    [JsonIgnore]
    public IReadOnlyCollection<DomainEvent> DomainEvents => _domainEvents.AsReadOnly();
    
    private void AddDomainEvent(DomainEvent domainEvent)
    {
        _domainEvents.Add(domainEvent);
    }

    public void ClearDomainEvents()
    {
        _domainEvents.Clear();
    }
}