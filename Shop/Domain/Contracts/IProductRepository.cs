using Shop.Domain.Entities;

namespace Shop.Domain.Contracts;

public interface IProductRepository
{
    Task SaveAsync(Product product);
    Product? GetById(Guid id);
    /// <summary>Asks the database, also if the product is loaded already.</summary>
    Task<bool> IsAvailableAsync(Guid id);
}
