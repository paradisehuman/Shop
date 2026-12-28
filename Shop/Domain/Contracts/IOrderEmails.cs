namespace Shop.Domain.Contracts;

public interface IOrderEmails
{
    /// <summary>Writes an email with what the customer bought and paid. Does nothing if their email is not confirmed.</summary>
    Task SendConfirmationAsync(Guid orderId);

    /// <summary>The same when the order is shipped.</summary>
    Task SendShippedAsync(Guid orderId);

    /// <summary>The same when the order is cancelled, by the customer or by the admin.</summary>
    Task SendCancelledAsync(Guid orderId);
}
