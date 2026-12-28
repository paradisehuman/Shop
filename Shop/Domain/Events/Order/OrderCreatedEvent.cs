using System.Text.Json.Serialization;

namespace Shop.Domain.Events.Order;

/// <summary>Carries only the ID. An order never changes and is never deleted, so consumers can read it.</summary>
public class OrderCreatedEvent : DomainEvent
{
    public Guid OrderId { get; }

    public OrderCreatedEvent(Entities.Order order)
    {
        OrderId = order.Id;
    }

    [JsonConstructor]
    public OrderCreatedEvent(Guid orderId)
    {
        OrderId = orderId;
    }
}
