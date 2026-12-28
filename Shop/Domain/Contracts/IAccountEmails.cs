namespace Shop.Domain.Contracts;

public interface IAccountEmails
{
    /// <summary>
    /// Writes an email with a link that confirms the customer's email. Does nothing if it is confirmed already.
    /// Returns false if the last one is less than five minutes old.
    /// </summary>
    Task<bool> SendConfirmationAsync(Guid customerId);

    /// <summary>
    /// Writes an email with a link for choosing a new password. Does nothing if the email has no account, or if the last
    /// one is less than five minutes old.
    /// </summary>
    Task SendPasswordResetAsync(string email);
}
