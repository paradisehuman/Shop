using Shop.Domain.Events;
using Shop.Infrastructure.Contracts;
using Shop.Infrastructure.Monitoring;

namespace Shop.Infrastructure;

public class RabbitMqDomainEventDispatcher(EventBus eventBus) : IDomainEventDispatcher
{
    public async Task Dispatch(DomainEvent domainEvent)
    {
        var bus = await eventBus.Connected;
        // Rebus reports sending only as a part of something else.
        using var span = ShopMonitoring.Source.StartActivity($"Send {domainEvent.GetType().Name}");
        // Rebus picks the topic from the event's runtime type.
        await bus.Publish(domainEvent);
    }
}
