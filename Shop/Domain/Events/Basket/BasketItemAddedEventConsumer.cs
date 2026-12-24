using Shop.Domain.Contracts;

namespace Shop.Domain.Events.Basket;

public class BasketItemAddedEventConsumer(IInbox inbox) : IdempotentConsumer<BasketItemAddedEvent>(inbox)
{
    protected override async Task HandleOnce(BasketItemAddedEvent message)
    {
        var item = message.Item;
        Console.WriteLine($"Item added to basket: {item.Product.Title}, Quantity: {item.Quantity}");
        await Task.CompletedTask;
    }
}