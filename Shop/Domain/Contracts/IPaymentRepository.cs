using Shop.Domain.Entities;

namespace Shop.Domain.Contracts;

public interface IPaymentRepository
{
    const string PayingForAnotherBasket = "You're already paying for another basket.";

    /// <summary>Adds the payment to the current unit of work. SaveAsync stores it together with the locked basket.</summary>
    void Add(Payment payment);
    Task<Payment?> FindAsync(Guid id);
    /// <summary>A customer has at most one open payment.</summary>
    Task<Payment?> GetOpenAsync(Guid customerId);
    /// <summary>Payments without an order whose money went back, or is on its way, since the given time. The newest first.</summary>
    Task<List<Payment>> GetReturnedAsync(Guid customerId, DateTimeOffset since);
    /// <summary>Also true for an order that was cancelled since.</summary>
    Task<bool> HasOrderAsync(Guid id);
    /// <summary>
    /// Payments whose time is over and whose end the provider has not told, the oldest first, and only as many as fit in one round.
    /// </summary>
    Task<List<Guid>> GetOverdueIdsAsync(DateTimeOffset now);
    /// <summary>Payments whose money should go back now. The same limit applies.</summary>
    Task<List<Guid>> GetIdsToReturnAsync(DateTimeOffset now);
    /// <summary>
    /// Saves everything, and always writes the payment, so that of two requests at the same moment only one succeeds.
    /// </summary>
    Task SaveAsync(Payment payment);
    /// <summary>False if another request was faster. Then nothing is saved, and everything has to be read again.</summary>
    Task<bool> TrySaveAsync(Payment payment);
    /// <summary>Forgets everything that was read and changed but not saved.</summary>
    void StartOver();
}
