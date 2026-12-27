using Microsoft.EntityFrameworkCore;
using Shop.Domain.Contracts;
using Shop.Domain.Entities;
using Shop.Domain.Enums;
using Shop.Infrastructure.DataAccess;

namespace Shop.Infrastructure.Repositories;

public class BasketRepository : IBasketRepository
{
    private readonly ShopDbContext _dbContext;

    public BasketRepository(ShopDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Basket? GetById(Guid id)
    {
        return _dbContext.Baskets.Include(b => b.Discount).Include(b => b.Items).ThenInclude(i => i.Product)
            .FirstOrDefault(b => b.Id == id);
    }

    public Basket? GetOpenByCustomerId(Guid customerId)
    {
        return _dbContext.Baskets.Include(b => b.Discount).Include(b => b.Items).ThenInclude(i => i.Product)
            .Where(b => b.CustomerId == customerId && b.Status == BasketStatus.Active)
            .OrderByDescending(b => b.LastChangedAt)
            .FirstOrDefault();
    }

    public IEnumerable<Basket> GetCompletedBaskets()
    {
        return _dbContext.Baskets.Include(b => b.Discount).Include(b => b.Items).ThenInclude(i => i.Product)
            .Where(b=>b.Status == BasketStatus.Completed)
            .ToList();
    }

    public Task<List<Guid>> GetInactiveIdsAsync(DateTimeOffset inactiveSince)
    {
        return _dbContext.Baskets
            .Where(b => b.Status == BasketStatus.Active && b.LastChangedAt < inactiveSince && b.Items.Any(i => i.IsReserved))
            .OrderBy(b => b.LastChangedAt)
            .Select(b => b.Id)
            .ToListAsync();
    }

    public async Task SaveAsync(Basket basket)
    {
        if (_dbContext.Entry(basket).State == EntityState.Detached)
        {
            _dbContext.Baskets.Add(basket);
        }
        else
        {
            // Always writes the basket row, so its row version also guards changes to its items.
            _dbContext.Entry(basket).State = EntityState.Modified;
        }

        await _dbContext.SaveChangesAsync();
    }
}