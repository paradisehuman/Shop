using Shop.Application.Contracts;
using Shop.Domain.Contracts;
using Shop.Domain.Entities;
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

    public Product? GetById(Guid id)
    {
        return productRepository.GetById(id);
    }
}