using Microsoft.EntityFrameworkCore;
using Shop.Domain.Contracts;
using Shop.Domain.Entities;
using Shop.Infrastructure.DataAccess;

namespace Shop.Infrastructure.Repositories;

public class ProductRepository(ShopDbContext dbContext) : IProductRepository
{
    public async Task SaveAsync(Product product)
    {
        if (dbContext.Entry(product).State == EntityState.Detached)
        {
            dbContext.Products.Add(product);
        }

        await dbContext.SaveChangesAsync();
    }
    
    public Product? GetById(Guid id)
    {
        return dbContext.Products.Find(id);
    }

    public Task<bool> IsAvailableAsync(Guid id)
    {
        return dbContext.Products.AnyAsync(p => p.Id == id && p.IsOnSale && p.Stock.Quantity > 0);
    }
}
