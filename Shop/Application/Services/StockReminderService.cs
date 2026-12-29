using Shop.Application.Contracts;
using Shop.Domain.Contracts;
using Shop.Domain.Entities;
using Shop.Domain.Exceptions;

namespace Shop.Application.Services;

public class StockReminderService(
    IStockReminderRepository reminderRepository,
    IProductRepository productRepository,
    ICustomerRepository customerRepository)
    : IStockReminderService
{
    public async Task AskAsync(Guid productId, Guid customerId)
    {
        var product = productRepository.GetById(productId) ?? throw new NotFoundException("Product not found.");
        if (!product.IsOnSale) throw new BusinessRuleException($"{product.Title} is no longer on sale.");
        if (product.IsAvailable) throw InStock();
        if (!await customerRepository.HasConfirmedEmailAsync(customerId))
            throw new BusinessRuleException("Please confirm your email first. Then we can write to you.");

        await reminderRepository.SaveAsync(new StockReminder(productId, customerId));

        // If the product came back since it was read, its emails may be written already, without this customer. If it comes
        // back after this check, they are written later and find the reminder.
        if (await productRepository.IsAvailableAsync(productId))
        {
            await reminderRepository.DeleteAsync(productId, customerId);
            throw InStock();
        }

        BusinessRuleException InStock() => new($"{product.Title} is in stock.");
    }

    public Task StopAsync(Guid productId, Guid customerId) => reminderRepository.DeleteAsync(productId, customerId);

    public Task<List<Guid>> GetProductIdsAsync(Guid customerId) => reminderRepository.GetProductIdsAsync(customerId);
}
