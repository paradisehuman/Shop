using System.Text.Json.Serialization;

namespace Shop.Domain.Events;

public abstract class DomainEvent
{
    [JsonInclude]
    public DateTime OccurredOn { get; private set; }

    protected DomainEvent()
    {
        OccurredOn = DateTime.UtcNow;
    }
}