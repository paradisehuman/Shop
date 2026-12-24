using System.Text.Json;
using Shop.Domain.Events;

namespace Shop.Infrastructure.Outbox;

/// <summary>An event waiting to be sent. It is saved with the change it describes and deleted once sent.</summary>
public class OutboxMessage
{
    public long Id { get; private set; }
    public string Type { get; private set; } = null!;
    public string Payload { get; private set; } = null!;
    public DateTime OccurredOn { get; private set; }

    /// <summary>Set when the event cannot be read. It is then skipped, so it does not block later events.</summary>
    public string? Error { get; private set; }

    private OutboxMessage()
    {
    }

    public OutboxMessage(DomainEvent domainEvent)
    {
        Type = domainEvent.GetType().FullName!;
        Payload = JsonSerializer.Serialize(domainEvent, domainEvent.GetType(), EventJson.Options);
        OccurredOn = domainEvent.OccurredOn;
    }

    public DomainEvent ReadEvent()
    {
        var type = typeof(DomainEvent).Assembly.GetType(Type, throwOnError: true)!;
        return (DomainEvent)JsonSerializer.Deserialize(Payload, type, EventJson.Options)!;
    }

    public void MarkUnreadable(string error) => Error = error;
}
