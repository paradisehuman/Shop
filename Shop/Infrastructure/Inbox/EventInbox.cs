using Microsoft.EntityFrameworkCore;
using Shop.Domain.Contracts;
using Shop.Infrastructure.DataAccess;

namespace Shop.Infrastructure.Inbox;

public class EventInbox(ShopDbContext dbContext, ILogger<EventInbox> logger) : IInbox
{
    public async Task HandleOnceAsync(Guid eventId, string consumer, Func<Task> handler)
    {
        if (await dbContext.InboxMessages.AnyAsync(m => m.EventId == eventId && m.Consumer == consumer))
        {
            logger.LogInformation("{Consumer} already handled event {EventId}, skipping it", consumer, eventId);
            return;
        }

        // The record and the handler's database changes are saved together or not at all. If two copies arrive at
        // once, the primary key makes the second insert fail. Rebus retries it, and the check above then skips it.
        await using var transaction = await dbContext.Database.BeginTransactionAsync();
        dbContext.InboxMessages.Add(new InboxMessage(eventId, consumer));
        await dbContext.SaveChangesAsync();

        await handler();

        await dbContext.SaveChangesAsync();
        await transaction.CommitAsync();
    }
}
