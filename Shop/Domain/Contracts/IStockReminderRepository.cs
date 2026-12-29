using Shop.Domain.Entities;

namespace Shop.Domain.Contracts;

public interface IStockReminderRepository
{
    /// <summary>Does nothing if the customer waits for the product already.</summary>
    Task SaveAsync(StockReminder reminder);
    /// <summary>Does nothing if there is none.</summary>
    Task DeleteAsync(Guid productId, Guid customerId);
    Task<List<Guid>> GetProductIdsAsync(Guid customerId);
}
