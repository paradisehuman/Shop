using Shop.Domain.Contracts;

namespace Shop.Domain.Events.Basket;

public class BasketItemsReleasedEventConsumer(IInbox inbox) : IdempotentConsumer<BasketItemsReleasedEvent>(inbox)
{
    protected override async Task HandleOnce(BasketItemsReleasedEvent message)
    {
        var basket = message.Basket;
        Console.WriteLine($"Basket {basket.Id} for customer {basket.CustomerId} was inactive, so its stock is back on sale.");
        await Task.CompletedTask;
    }
}
