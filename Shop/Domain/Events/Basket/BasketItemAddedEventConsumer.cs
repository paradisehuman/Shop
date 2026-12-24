using Rebus.Handlers;

namespace Shop.Domain.Events.Basket;

public class BasketItemAddedEventConsumer : IHandleMessages<BasketItemAddedEvent>
{
    public async Task Handle(BasketItemAddedEvent message)
    {
        var item = message.Item;
        Console.WriteLine($"Item added to basket: {item.Product.Title}, Quantity: {item.Quantity}");
        await Task.CompletedTask;
    }
}