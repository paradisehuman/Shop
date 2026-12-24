using Shop.Domain.Contracts;

namespace Shop.Domain.Events.Product;

public class ProductCreatedEventConsumer(IInbox inbox) : IdempotentConsumer<ProductCreatedEvent>(inbox)
{
    protected override async Task HandleOnce(ProductCreatedEvent message)
    {
        var product = message.Product;
        Console.WriteLine($"Product created: {product.Title}");
        await Task.CompletedTask;
    }
}