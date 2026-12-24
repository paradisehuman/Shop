using Rebus.Bus;
using Shop.Domain.Events;
using Shop.Infrastructure.Contracts;

namespace Shop.Infrastructure;

public class RabbitMqDomainEventDispatcher(IBus bus) : IDomainEventDispatcher
{
    // Rebus picks the topic from the event's runtime type.
    public Task Dispatch(DomainEvent domainEvent) => bus.Publish(domainEvent);
}
