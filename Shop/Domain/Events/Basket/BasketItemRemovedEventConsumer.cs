using Shop.Domain.Contracts;

namespace Shop.Domain.Events.Basket;

public class BasketItemRemovedEventConsumer(IInbox inbox) : IdempotentConsumer<BasketItemRemovedEvent>(inbox)
{
    protected override async Task HandleOnce(BasketItemRemovedEvent message)
    {
        var item = message.Item;
        Console.WriteLine($"Item removed from basket: {item.Product.Title}");
        await Task.CompletedTask;
    }
}