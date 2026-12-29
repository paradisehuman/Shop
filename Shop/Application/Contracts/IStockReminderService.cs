namespace Shop.Application.Contracts;

/// <summary>Emails for customers who wait for a sold-out product.</summary>
public interface IStockReminderService
{
    Task AskAsync(Guid productId, Guid customerId);
    Task StopAsync(Guid productId, Guid customerId);
    Task<List<Guid>> GetProductIdsAsync(Guid customerId);
}
