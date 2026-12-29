namespace Shop.Domain.Contracts;

public interface IStockReminderEmails
{
    /// <summary>
    /// Writes an email to everyone who waits for the product, and deletes their reminders. If the product is not available
    /// any more, they all keep waiting.
    /// </summary>
    Task SendAsync(Guid productId);
}
