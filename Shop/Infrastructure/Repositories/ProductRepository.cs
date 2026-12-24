using Microsoft.EntityFrameworkCore;
using Shop.Domain.Contracts;
using Shop.Domain.Entities;
using Shop.Infrastructure.Contracts;
using Shop.Infrastructure.DataAccess;

namespace Shop.Infrastructure.Repositories;

public class ProductRepository(ShopDbContext dbContext, IDomainEventDispatcher dispatcher) : IProductRepository
{
    public async Task SaveAsync(Product product)
    {
        if (dbContext.Entry(product).State == EntityState.Detached)
        {
            dbContext.Products.Add(product);
        }
        else
        {
            dbContext.Products.Update(product);
        }
        
        await dbContext.SaveChangesAsync();

        await dispatcher.DispatchAll(product.DomainEvents);
        await dispatcher.DispatchAll(product.Stock.DomainEvents);
        product.ClearDomainEvents();
        product.Stock.ClearDomainEvents();
    }
    
    public Product? GetById(Guid id)
    {
        return dbContext.Products.Find(id);
    }
}
