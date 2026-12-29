namespace Shop.Domain.Contracts;

public interface IPaymentEmails
{
    /// <summary>
    /// Writes an email that there is no order and that the money goes back. Does nothing if the customer's email is not
    /// confirmed.
    /// </summary>
    Task SendRefusedAsync(Guid paymentId);
}
