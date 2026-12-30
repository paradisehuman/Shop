using Shop.Domain.Entities;

namespace Shop.Application.Contracts;

/// <summary>
/// Finishes payments. The provider's message, the customer who comes back and the background job may all arrive at the same
/// moment: each asks the provider what happened, and one of them creates the order.
/// </summary>
public interface IPaymentService
{
    /// <summary>Someone else's payment is reported as not found, like an unknown one.</summary>
    Task<Payment> GetAsync(Guid id, Guid customerId);

    /// <summary>The payment that the customer has not finished, or null.</summary>
    Task<Payment?> GetOpenAsync(Guid customerId);

    /// <summary>Payments that gave no order, so that their money went back or is on its way. The newest first.</summary>
    Task<List<Payment>> GetReturnedAsync(Guid customerId);

    /// <summary>Whether the payment became an order. Its money can still go back, if the order is cancelled.</summary>
    Task<bool> HasOrderAsync(Guid id);

    /// <summary>
    /// For the customer who comes back. Without an answer from the provider, the payment stays as it is.
    /// </summary>
    Task<Payment> CheckAsync(Guid id, Guid customerId);

    /// <summary>Closes the payment page and unlocks the basket, unless the customer has just paid.</summary>
    Task<Payment> StopAsync(Guid id, Guid customerId);

    /// <summary>The provider says that something has happened. Anyone could say so, which is why this asks the provider.</summary>
    Task HandleMessageAsync(Guid id);

    /// <summary>Ends a payment whose time is over.</summary>
    Task SettleOverdueAsync(Guid id);

    /// <summary>Sends the money back. If that fails, it is tried again later, and the exception is for the log.</summary>
    Task ReturnMoneyAsync(Guid id);

    /// <summary>The same for items that came back: gives the part of the payment back that was paid for them.</summary>
    Task RefundReturnAsync(Guid returnId);
}
