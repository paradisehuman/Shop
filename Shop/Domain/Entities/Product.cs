using System.Text.Json.Serialization;
using Shop.Domain.Contracts;
using Shop.Domain.Events;
using Shop.Domain.Events.Product;
using Shop.Domain.Exceptions;
using Shop.Domain.ValueObjects;

namespace Shop.Domain.Entities;

public class Product : IAggregateRoot, IHasDomainEvents
{
    public Guid Id { get; private set; }
    public string Picture { get; private set; }
    public string Title { get; private set; }
    public string Description { get; private set; }
    public Price Price { get; private set; }
    public Stock Stock { get; private set; }

    /// <summary>False hides the product from customers. The initial value also covers events stored before this existed.</summary>
    [JsonInclude] public bool IsOnSale { get; private set; } = true;

    private Product()
    {
    }

    public Product(string picture, string title, string description, Price price, Stock initialStock)
    {
        Picture = picture;
        Title = title;
        Description = description;
        Price = price;
        Stock = initialStock;

        AddDomainEvent(new ProductCreatedEvent(this));
    }

    [JsonConstructor]
    public Product(Guid id, string picture, string title, string description, Price price, Stock stock)
    {
        Id = id;
        Picture = picture;
        Title = title;
        Description = description;
        Price = price;
        Stock = stock;
    }

    public void Update(string picture, string title, string description, Price price)
    {
        Picture = picture;
        Title = title;
        Description = description;
        Price = price;
    }

    public void PutOnSale(bool isOnSale)
    {
        IsOnSale = isOnSale;
    }

    /// <summary>Adds to the stock, or takes away from it if the change is negative.</summary>
    public void ChangeStock(int change)
    {
        if (change == 0) throw new BusinessRuleException("Enter how many to add or remove.");
        if (change < 0 && !Stock.IsInStock(-change))
            throw new BusinessRuleException($"There are only {Stock.Quantity} in stock.");

        if (change > 0) Stock.IncreaseStock(change);
        else Stock.ReduceStock(-change);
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