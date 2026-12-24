using Rebus.Handlers;

namespace Shop.Domain.Events.Product;

public class ProductCreatedEventConsumer : IHandleMessages<ProductCreatedEvent>
{
    public async Task Handle(ProductCreatedEvent message)
    {
        var product = message.Product;
        Console.WriteLine($"Product created: {product.Title}");
        await Task.CompletedTask;
    }
}