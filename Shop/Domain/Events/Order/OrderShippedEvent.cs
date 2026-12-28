using System.Text.Json.Serialization;

namespace Shop.Domain.Events.Order;

/// <summary>Carries only the ID, so that the address stays out of RabbitMQ.</summary>
public class OrderShippedEvent : DomainEvent
{
    public Guid OrderId { get; }

    public OrderShippedEvent(Entities.Order order)
    {
        OrderId = order.Id;
    }

    [JsonConstructor]
    public OrderShippedEvent(Guid orderId)
    {
        OrderId = orderId;
    }
}
