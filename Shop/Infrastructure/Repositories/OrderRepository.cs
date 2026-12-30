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
        return WithEverything().AsNoTracking().FirstOrDefaultAsync(o => o.Id == id);
    }

    public Task<Order?> FindAsync(Guid id)
    {
        return WithEverything().FirstOrDefaultAsync(o => o.Id == id);
    }

    public Task SaveAsync(Order order)
    {
        // Always writes the order row, so its row version also guards its returns.
        var entry = dbContext.Entry(order);
        if (entry.State != EntityState.Added) entry.State = EntityState.Modified;

        return dbContext.SaveChangesAsync();
    }

    public Task<List<Order>> GetByCustomerIdAsync(Guid customerId)
    {
        return WithEverything().AsNoTracking()
            .Where(o => o.CustomerId == customerId)
            .OrderByDescending(o => o.CreatedAt)
            .ThenBy(o => o.Id)
            .ToListAsync();
    }

    public Task<decimal> GetDiscountTotalAsync()
    {
        return dbContext.Orders
            .Where(o => o.CancelledAt == null)
            .Select(o => o.Items.Sum(i => i.UnitPrice.Value * i.Quantity) - o.TotalPrice.Value
                         // The same for what came back.
                         - o.Returns.Where(r => r.ArrivedAt != null).SelectMany(r => r.Items).Sum(i => i.UnitPrice.Value * i.Quantity)
                         + o.Returns.Where(r => r.ArrivedAt != null).Sum(r => r.Amount!.Value))
            .SumAsync();
    }

    /// <summary>With one query for each list, because both in one would multiply their rows.</summary>
    private IQueryable<Order> WithEverything() => dbContext.Orders
        .Include(o => o.Items)
        .Include(o => o.Payment)
        .Include(o => o.Returns.OrderBy(r => r.CreatedAt)).ThenInclude(r => r.Items)
        .AsSplitQuery();
}