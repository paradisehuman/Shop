using Microsoft.EntityFrameworkCore;
using Shop.Domain.Contracts;
using Shop.Domain.Entities;
using Shop.Infrastructure.DataAccess;

namespace Shop.Infrastructure.Repositories;

public class CustomerRepository(ShopDbContext dbContext) : ICustomerRepository
{
    public async Task SaveAsync(Customer customer)
    {
        dbContext.Customers.Add(customer);
        await dbContext.SaveChangesAsync();
    }

    public Task<bool> ExistsAsync(Guid id)
    {
        return dbContext.Customers.AnyAsync(c => c.Id == id);
    }
}
