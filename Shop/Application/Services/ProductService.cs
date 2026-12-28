using Shop.Application.Contracts;
using Shop.Domain.Contracts;
using Shop.Domain.Entities;
using Shop.Domain.Exceptions;
using Shop.Domain.ValueObjects;

namespace Shop.Application.Services;

public class ProductService(IProductRepository productRepository) : IProductService
{
    public async Task<Guid> CreateProductAsync(string picture, string title, string description, decimal price,
        int initialStock)
    {
        var product = new Product(picture, title, description, new Price(price), new Stock(initialStock));
        await productRepository.SaveAsync(product);
        return product.Id;
    }

    public Task UpdateProductAsync(Guid id, string picture, string title, string description, decimal price) =>
        ChangeAsync(id, product => product.Update(picture, title, description, new Price(price)));

    public Task ChangeStockAsync(Guid id, int change) => ChangeAsync(id, product => product.ChangeStock(change));

    public Task PutOnSaleAsync(Guid id, bool isOnSale) => ChangeAsync(id, product => product.PutOnSale(isOnSale));

    private async Task ChangeAsync(Guid id, Action<Product> change)
    {
        var product = GetById(id) ?? throw new NotFoundException("Product not found.");
        change(product);
        await productRepository.SaveAsync(product);
    }

    public Product? GetById(Guid id)
    {
        return productRepository.GetById(id);
    }
}