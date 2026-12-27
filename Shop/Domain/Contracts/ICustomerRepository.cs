namespace Shop.Domain.Contracts;

public interface ICustomerRepository
{
    Task<bool> ExistsAsync(Guid id);
}