using Shop.Domain.Contracts;

namespace Shop.Domain.Events.Product;

public class ProductAvailableEventConsumer(IInbox inbox, IStockReminderEmails emails) : IdempotentConsumer<ProductAvailableEvent>(inbox)
{
    protected override Task HandleOnce(ProductAvailableEvent message) => emails.SendAsync(message.ProductId);
}
