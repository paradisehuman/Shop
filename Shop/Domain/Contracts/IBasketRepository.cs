using Shop.Domain.Entities;

namespace Shop.Domain.Contracts;

public interface IBasketRepository
{
    Basket? GetById(Guid id);
    IEnumerable<Basket> GetCompletedBaskets();
    /// <summary>Open baskets that still hold stock and have not changed since the given time, the oldest first.</summary>
    Task<List<Guid>> GetInactiveIdsAsync(DateTimeOffset inactiveSince);
    Task SaveAsync(Basket basket);
}
