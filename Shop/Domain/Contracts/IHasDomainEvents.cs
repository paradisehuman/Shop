using Shop.Domain.Events;

namespace Shop.Domain.Contracts;

public interface IHasDomainEvents
{
    IReadOnlyCollection<DomainEvent> DomainEvents { get; }
    void ClearDomainEvents();
}
