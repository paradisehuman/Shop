namespace Shop.Application.Contracts;

public interface IAccountService
{
    /// <summary>Creates a customer with an account and signs them in. Returns the customer's ID.</summary>
    Task<Guid> RegisterAsync(string firstName, string email, string password);
    Task SignInAsync(string email, string password);
    Task SignOutAsync();

    /// <summary>Sends another link that confirms the customer's email.</summary>
    Task SendConfirmationAsync(Guid customerId);
    Task ConfirmEmailAsync(Guid accountId, string token);

    /// <summary>Sends a link for choosing a new password. Never tells whether the email has an account.</summary>
    Task SendPasswordResetAsync(string email);
    /// <summary>Also unblocks the account, confirms its email and signs out its other devices.</summary>
    Task ResetPasswordAsync(Guid accountId, string token, string password);
}
