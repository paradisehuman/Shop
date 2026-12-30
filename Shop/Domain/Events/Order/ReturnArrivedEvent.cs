namespace Shop.Domain.Events.Order;

/// <summary>The parcel of a return is here. Carries only the ID, like the events about orders.</summary>
public class ReturnArrivedEvent(Guid returnId) : DomainEvent
{
    public Guid ReturnId { get; } = returnId;
}
