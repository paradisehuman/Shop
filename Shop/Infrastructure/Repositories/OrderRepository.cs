using Microsoft.EntityFrameworkCore;
using Shop.Domain.Contracts;
using Shop.Domain.Entities;
using Shop.Infrastructure.DataAccess;

namespace Shop.Infrastructure.Repositories;

public class OrderRepository(ShopDbContext dbContext) : IOrderRepository
{
    public void Add(Order order)
    {
        dbContext.Orders.Add(order);
    }

    public Task<Order?> GetByIdAsync(Guid id)
    {
        return dbContext.Orders.AsNoTracking().Include(o => o.Items).Include(o => o.Payment).FirstOrDefaultAsync(o => o.Id == id);
    }

    public Task<Order?> FindAsync(Guid id)
    {
        return dbContext.Orders.Include(o => o.Items).Include(o => o.Payment).FirstOrDefaultAsync(o => o.Id == id);
    }

    public Task SaveAsync(Order order)
    {
        return dbContext.SaveChangesAsync();
    }

    public Task<List<Order>> GetByCustomerIdAsync(Guid customerId)
    {
        return dbContext.Orders.AsNoTracking()
            .Include(o => o.Items)
            .Include(o => o.Payment)
            .Where(o => o.CustomerId == customerId)
            .OrderByDescending(o => o.CreatedAt)
            .ThenBy(o => o.Id)
            .ToListAsync();
    }

    public Task<decimal> GetDiscountTotalAsync()
    {
        return dbContext.Orders
            .Where(o => o.CancelledAt == null)
            .Select(o => o.Items.Sum(i => i.UnitPrice.Value * i.Quantity) - o.TotalPrice.Value)
            .SumAsync();
    }
}