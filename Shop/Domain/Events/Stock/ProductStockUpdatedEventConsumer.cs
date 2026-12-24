using Shop.Domain.Contracts;

namespace Shop.Domain.Events.Stock;

public class ProductStockUpdatedEventConsumer(IInbox inbox) : IdempotentConsumer<ProductStockUpdatedEvent>(inbox)
{
    protected override async Task HandleOnce(ProductStockUpdatedEvent message)
    {
        var quantityChange = message.QuantityChange;
        Console.WriteLine($"Product stock updated, Quantity Change: {quantityChange}");
        await Task.CompletedTask;
    }
}
