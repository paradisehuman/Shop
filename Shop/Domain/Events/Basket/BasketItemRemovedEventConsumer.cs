using Rebus.Handlers;

namespace Shop.Domain.Events.Basket;

public class BasketItemRemovedEventConsumer : IHandleMessages<BasketItemRemovedEvent>
{
    public async Task Handle(BasketItemRemovedEvent message)
    {
        var item = message.Item;
        Console.WriteLine($"Item removed from basket: {item.Product.Title}");
        await Task.CompletedTask;
    }
}