using Microsoft.EntityFrameworkCore;
using Shop.Domain.Contracts;
using Shop.Infrastructure.DataAccess;

namespace Shop.Infrastructure.Repositories;

public class CustomerRepository(ShopDbContext dbContext) : ICustomerRepository
{
    public Task<bool> ExistsAsync(Guid id)
    {
        return dbContext.Customers.AnyAsync(c => c.Id == id);
    }
}
