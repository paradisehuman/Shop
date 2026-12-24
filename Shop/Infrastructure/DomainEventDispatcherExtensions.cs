using Shop.Domain.Events;
using Shop.Infrastructure.Contracts;

namespace Shop.Infrastructure;

public static class DomainEventDispatcherExtensions
{
    /// <summary>Call after SaveChangesAsync, so a failed save never announces a change.</summary>
    public static async Task DispatchAll(this IDomainEventDispatcher dispatcher, IEnumerable<DomainEvent> events)
    {
        foreach (var domainEvent in events)
        {
            await dispatcher.Dispatch(domainEvent);
        }
    }
}
