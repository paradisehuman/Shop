namespace Shop.Application.Contracts;

public interface ICustomerService
{
    Task<Guid> CreateCustomerAsync(string firstName);
}