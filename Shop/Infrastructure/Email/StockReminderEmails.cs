using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Shop.Domain.Contracts;
using Shop.Infrastructure.DataAccess;
using Shop.Infrastructure.Options;

namespace Shop.Infrastructure.Email;

public class StockReminderEmails(ShopDbContext dbContext, IOptions<EmailOptions> options) : IStockReminderEmails
{
    public async Task SendAsync(Guid productId)
    {
        var title = await dbContext.Products
            .Where(p => p.Id == productId && p.IsOnSale && p.Stock.Quantity > 0)
            .Select(p => p.Title)
            .SingleOrDefaultAsync();
        if (title is null) return;

        // Someone without a confirmed address keeps waiting.
        var waiting = await dbContext.StockReminders.Where(r => r.ProductId == productId)
            .Join(dbContext.Users.Where(a => a.EmailConfirmed), r => r.CustomerId, a => a.CustomerId,
                (r, a) => new { Reminder = r, a.Email })
            .ToListAsync();

        foreach (var (reminder, address) in waiting.Select(w => (w.Reminder, w.Email!)))
        {
            // The title is only in the body, because a subject has room for 200 characters.
            dbContext.Emails.Add(new EmailMessage(address, "A product you wanted is back",
                $"""
                 Hello,

                 {title} is back in stock. We can't keep one for you, so it may sell out again.

                 You can find it here:
                 {options.Value.ShopUrl.TrimEnd('/')}

                 We only write once. If you miss it, you can ask for another email there.
                 """));

            // If another copy of the API or the customer deletes it first, this save fails, and the event is tried again.
            dbContext.StockReminders.Remove(reminder);
        }

        await dbContext.SaveChangesAsync();
    }
}
