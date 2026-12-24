using Rebus.Handlers;
using Shop.Domain.Contracts;

namespace Shop.Domain.Events;

/// <summary>Base class for event consumers. An event that is delivered twice is handled once.</summary>
public abstract class IdempotentConsumer<TEvent>(IInbox inbox) : IHandleMessages<TEvent> where TEvent : DomainEvent
{
    public Task Handle(TEvent message) =>
        inbox.HandleOnceAsync(message.EventId, GetType().Name, () => HandleOnce(message));

    protected abstract Task HandleOnce(TEvent message);
}
