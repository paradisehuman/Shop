using Microsoft.EntityFrameworkCore;
using Shop.Domain.Contracts;
using Shop.Domain.Entities;
using Shop.Infrastructure.DataAccess;

namespace Shop.Infrastructure.Repositories;

public class StockReminderRepository(ShopDbContext dbContext) : IStockReminderRepository
{
    public async Task SaveAsync(StockReminder reminder)
    {
        if (await ExistsAsync(reminder)) return;

        var entry = dbContext.StockReminders.Add(reminder);
        try
        {
            await dbContext.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // The same customer may have asked twice at once. Then the other request has saved it.
            entry.State = EntityState.Detached;
            if (!await ExistsAsync(reminder)) throw;
        }
    }

    // One statement, because the reminder may be used up at the same moment.
    public Task DeleteAsync(Guid productId, Guid customerId) => dbContext.StockReminders
        .Where(r => r.ProductId == productId && r.CustomerId == customerId)
        .ExecuteDeleteAsync();

    public Task<List<Guid>> GetProductIdsAsync(Guid customerId) =>
        dbContext.StockReminders.Where(r => r.CustomerId == customerId).Select(r => r.ProductId).ToListAsync();

    private Task<bool> ExistsAsync(StockReminder reminder) =>
        dbContext.StockReminders.AnyAsync(r => r.ProductId == reminder.ProductId && r.CustomerId == reminder.CustomerId);
}
