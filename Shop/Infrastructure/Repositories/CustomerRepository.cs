using Microsoft.EntityFrameworkCore;
using Shop.Domain.Contracts;
using Shop.Domain.Entities;
using Shop.Infrastructure.Contracts;
using Shop.Infrastructure.DataAccess;

namespace Shop.Infrastructure.Repositories;

public class CustomerRepository(ShopDbContext dbContext, IDomainEventDispatcher dispatcher) : ICustomerRepository
{
    public async Task SaveAsync(Customer customer)
    {
        dbContext.Customers.Add(customer);
        await dbContext.SaveChangesAsync();

        await dispatcher.DispatchAll(customer.DomainEvents);
        customer.ClearDomainEvents();
    }

    public Task<bool> ExistsAsync(Guid id)
    {
        return dbContext.Customers.AnyAsync(c => c.Id == id);
    }
}