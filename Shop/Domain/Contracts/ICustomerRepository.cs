namespace Shop.Domain.Contracts;

public interface ICustomerRepository
{
    Task<bool> ExistsAsync(Guid id);
    /// <summary>Without this, an email about shopping could reach a stranger.</summary>
    Task<bool> HasConfirmedEmailAsync(Guid id);
}