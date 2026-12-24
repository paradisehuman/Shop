namespace Shop.Infrastructure.Inbox;

/// <summary>Records that a consumer has handled an event. The event id and consumer are the key.</summary>
public class InboxMessage
{
    public Guid EventId { get; private set; }
    public string Consumer { get; private set; } = null!;
    public DateTime HandledOn { get; private set; }

    private InboxMessage()
    {
    }

    public InboxMessage(Guid eventId, string consumer)
    {
        EventId = eventId;
        Consumer = consumer;
        HandledOn = DateTime.UtcNow;
    }
}
