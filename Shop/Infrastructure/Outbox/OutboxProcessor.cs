using Microsoft.EntityFrameworkCore;
using Shop.Domain.Events;
using Shop.Infrastructure.Contracts;
using Shop.Infrastructure.DataAccess;

namespace Shop.Infrastructure.Outbox;

public class OutboxProcessor(ShopDbContext dbContext, IDomainEventDispatcher dispatcher, ILogger<OutboxProcessor> logger)
{
    private const int BatchSize = 50;

    /// <summary>
    /// Sends waiting events, oldest first. If sending fails, the event stays in the outbox for the next run.
    /// An event is sent again if the app stops between sending and deleting it.
    /// </summary>
    public async Task SendPendingAsync(CancellationToken cancellationToken = default)
    {
        var messages = await dbContext.OutboxMessages
            .Where(m => m.Error == null)
            .OrderBy(m => m.Id)
            .Take(BatchSize)
            .ToListAsync(cancellationToken);

        foreach (var message in messages)
        {
            if (TryRead(message, out var domainEvent))
            {
                await dispatcher.Dispatch(domainEvent);
                dbContext.OutboxMessages.Remove(message);
            }

            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    private bool TryRead(OutboxMessage message, out DomainEvent domainEvent)
    {
        try
        {
            domainEvent = message.ReadEvent();
            return true;
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Outbox message {Id} cannot be read and will be skipped", message.Id);
            message.MarkUnreadable(exception.Message);
            domainEvent = null!;
            return false;
        }
    }
}
