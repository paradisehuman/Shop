namespace Shop.Domain.Contracts;

public interface IReturnEmails
{
    /// <summary>
    /// Writes an email that says where to send the parcel. Does nothing if the customer's email is not confirmed, or if the return
    /// is no longer expected.
    /// </summary>
    Task SendRegisteredAsync(Guid returnId);

    /// <summary>The same when the parcel is here, with the money that goes back.</summary>
    Task SendArrivedAsync(Guid returnId);
}
