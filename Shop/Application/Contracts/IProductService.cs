using Shop.Domain.Entities;

namespace Shop.Application.Contracts;

public interface IProductService
{
    Task<Guid> CreateProductAsync(string picture, string title, string description, decimal price, int initialStock);
    Task UpdateProductAsync(Guid id, string picture, string title, string description, decimal price);
    /// <summary>Adds to the stock, or takes away from it if the change is negative.</summary>
    Task ChangeStockAsync(Guid id, int change);
    /// <summary>Shows the product in the shop, or hides it. Baskets that already hold it can still buy it.</summary>
    Task PutOnSaleAsync(Guid id, bool isOnSale);
    Product? GetById(Guid id);
}