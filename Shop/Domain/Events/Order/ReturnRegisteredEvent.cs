namespace Shop.Domain.Events.Order;

/// <summary>The customer will send something back. Carries only the ID, like the events about orders.</summary>
public class ReturnRegisteredEvent(Guid returnId) : DomainEvent
{
    public Guid ReturnId { get; } = returnId;
}
