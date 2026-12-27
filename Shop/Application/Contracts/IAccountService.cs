namespace Shop.Application.Contracts;

public interface IAccountService
{
    /// <summary>Creates a customer with an account and signs them in. Returns the customer's ID.</summary>
    Task<Guid> RegisterAsync(string firstName, string email, string password);
    Task SignInAsync(string email, string password);
    Task SignOutAsync();
}
