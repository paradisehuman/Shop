using Shop.Domain.Contracts;
using Shop.Domain.ValueObjects;

namespace Shop.Domain.Entities;

public class Order : IAggregateRoot
{
    public Guid Id { get; private set; }
    public Guid CustomerId { get; private set; }
    public List<OrderItem> Items { get; private set; } = [];
    public Price TotalPrice { get; private set; }

    private Order()
    {
    }

    public Order(Guid customerId, IEnumerable<BasketItem> items, Price totalPrice)
    {
        CustomerId = customerId;
        Items = items.Select(item => new OrderItem(item)).ToList();
        TotalPrice = totalPrice;
    }
}