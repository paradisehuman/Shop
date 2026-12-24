using Rebus.Handlers;

namespace Shop.Domain.Events.Stock;

public class ProductStockUpdatedEventConsumer : IHandleMessages<ProductStockUpdatedEvent>
{
    public async Task Handle(ProductStockUpdatedEvent message)
    {
        var quantityChange = message.QuantityChange;
        Console.WriteLine($"Product stock updated, Quantity Change: {quantityChange}");
        await Task.CompletedTask;
    }
}
