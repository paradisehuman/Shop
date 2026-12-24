using System.Text.Json.Serialization;

namespace Shop.Domain.Events;

public abstract class DomainEvent
{
    /// <summary>Stays the same when the event is delivered again, so consumers can recognise repeats.</summary>
    [JsonInclude]
    public Guid EventId { get; private set; } = Guid.NewGuid();

    [JsonInclude]
    public DateTime OccurredOn { get; private set; }

    protected DomainEvent()
    {
        OccurredOn = DateTime.UtcNow;
    }
}