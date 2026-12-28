using Shop.Domain.Contracts;
using Shop.Domain.Exceptions;
using System.Text.Json.Serialization;
using Shop.Domain.Enums;
using Shop.Domain.Events;
using Shop.Domain.Events.Discount;

namespace Shop.Domain.Entities;

public class Discount : IHasDomainEvents
{
    [JsonInclude] // the setter is private, so event consumers would otherwise read an empty id
    public Guid Id { get; private set; }
    public decimal Value { get; private set; }
    public string Title { get; private set; }
    public Guid CustomerId { get; private set; }
    [JsonInclude] public Customer Customer { get; private set; }
    [JsonInclude] public DiscountStatus Status { get; private set; }

    private Discount() { } 

    public Discount(decimal value, string title, Guid customerId)
    {
        Value = value;
        Title = title;
        CustomerId = customerId;
        Status = DiscountStatus.Active;
        
        AddDomainEvent(new DiscountCreatedEvent(this));
    }
    
    public void MarkAsUsed()
    {
        if (Status != DiscountStatus.Active)
        {
            throw new BusinessRuleException("Discount is not active and cannot be used.");
        }

        Status = DiscountStatus.Used;
    }

    /// <summary>For a cancelled purchase, or people could buy and cancel just to get a discount.</summary>
    public void TakeBack()
    {
        if (Status != DiscountStatus.Active)
        {
            throw new BusinessRuleException("Discount is not active and cannot be taken back.");
        }

        Status = DiscountStatus.TakenBack;
    }

    private readonly List<DomainEvent> _domainEvents = [];
    [JsonIgnore]
    public IReadOnlyCollection<DomainEvent> DomainEvents => _domainEvents.AsReadOnly();
    protected void AddDomainEvent(DomainEvent eventItem)
    {
        _domainEvents.Add(eventItem);
    }

    public void ClearDomainEvents()
    {
        _domainEvents.Clear();
    }
}

