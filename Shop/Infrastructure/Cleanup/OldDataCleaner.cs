using Microsoft.EntityFrameworkCore;
using Shop.Domain.Enums;
using Shop.Infrastructure.DataAccess;

namespace Shop.Infrastructure.Cleanup;

/// <summary>Deletes rows that nothing needs any more. It works in small batches, so that no request waits for long.</summary>
public class OldDataCleaner(ShopDbContext dbContext)
{
    private const int BatchSize = 500;

    /// <summary>Deletes baskets with their items, bought or not, but none that still holds stock for its customer.</summary>
    public async Task<int> DeleteBasketsAsync(DateTimeOffset unchangedSince, CancellationToken cancellationToken = default)
    {
        var old = dbContext.Baskets.Where(b => b.LastChangedAt < unchangedSince &&
                                               (b.Status == BasketStatus.Completed ||
                                                (b.Status == BasketStatus.Active && !b.Items.Any(i => i.IsReserved))));
        var deleted = 0;
        List<Guid> batch;
        do
        {
            batch = await old.OrderBy(b => b.LastChangedAt).Select(b => b.Id).Take(BatchSize).ToListAsync(cancellationToken);

            // Checks again that they are old: a customer may have changed one since it was found.
            deleted += await old.Where(b => batch.Contains(b.Id)).ExecuteDeleteAsync(cancellationToken);
        } while (batch.Count == BatchSize);

        return deleted;
    }

    /// <summary>
    /// Deletes payments that nobody has paid, once the provider has said so. All others are kept, because money has moved.
    /// </summary>
    public async Task<int> DeleteUnpaidPaymentsAsync(DateTimeOffset createdBefore, CancellationToken cancellationToken = default)
    {
        var unpaid = dbContext.Payments.Where(p => p.Status == PaymentStatus.NotPaid && p.NextTryOn == null && p.CreatedAt < createdBefore);
        var deleted = 0;
        List<Guid> batch;
        do
        {
            batch = await unpaid.OrderBy(p => p.CreatedAt).Select(p => p.Id).Take(BatchSize).ToListAsync(cancellationToken);

            // Checks again that they are unpaid: the provider may have reported one as paid since it was found.
            deleted += await unpaid.Where(p => batch.Contains(p.Id)).ExecuteDeleteAsync(cancellationToken);
        } while (batch.Count == BatchSize);

        return deleted;
    }

    /// <summary>After this, an event from before that time would be handled again if it arrived once more.</summary>
    public async Task<int> DeleteInboxMessagesAsync(DateTime handledBefore, CancellationToken cancellationToken = default)
    {
        var deleted = 0;
        int batch;
        do
        {
            batch = await dbContext.InboxMessages.Where(m => m.HandledOn < handledBefore)
                .OrderBy(m => m.HandledOn).Take(BatchSize).ExecuteDeleteAsync(cancellationToken);
            deleted += batch;
        } while (batch == BatchSize);

        return deleted;
    }
}
