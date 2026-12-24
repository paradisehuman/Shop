using System.Text.Json.Serialization;
using Shop.Domain.Exceptions;
using Shop.Domain.Contracts;
using Shop.Domain.Events;
using Shop.Domain.Events.Customer;

namespace Shop.Domain.Entities;

public class Customer : IAggregateRoot, IHasDomainEvents
{
    [JsonInclude] // the setter is private, so event consumers would otherwise read an empty id
    public Guid Id { get; private set; }
    public string FirstName { get; private set; }

    private Customer()
    {
    }

    public Customer(string firstName)
    {
        if (firstName.Length > 100) throw new BusinessRuleException("First name cannot be longer than 100 characters.");
        FirstName = firstName;

        AddDomainEvent(new CustomerCreatedEvent(this));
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