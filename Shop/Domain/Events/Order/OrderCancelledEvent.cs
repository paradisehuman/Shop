using System.Text.Json.Serialization;

namespace Shop.Domain.Events.Order;

/// <summary>Carries only the ID, so that the address stays out of RabbitMQ.</summary>
public class OrderCancelledEvent : DomainEvent
{
    public Guid OrderId { get; }

    public OrderCancelledEvent(Entities.Order order)
    {
        OrderId = order.Id;
    }

    [JsonConstructor]
    public OrderCancelledEvent(Guid orderId)
    {
        OrderId = orderId;
    }
}
