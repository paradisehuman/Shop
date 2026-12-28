using Shop.Domain.Events;
using Shop.Infrastructure.Contracts;

namespace Shop.Infrastructure;

public class RabbitMqDomainEventDispatcher(EventBus eventBus) : IDomainEventDispatcher
{
    public async Task Dispatch(DomainEvent domainEvent)
    {
        var bus = await eventBus.Connected;
        // Rebus picks the topic from the event's runtime type.
        await bus.Publish(domainEvent);
    }
}
