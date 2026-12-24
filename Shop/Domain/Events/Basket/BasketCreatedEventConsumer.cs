using Shop.Domain.Contracts;

namespace Shop.Domain.Events.Basket;

public class BasketCreatedEventConsumer(IInbox inbox) : IdempotentConsumer<BasketCreatedEvent>(inbox)
{
    protected override async Task HandleOnce(BasketCreatedEvent message)
    {
        var basketId = message.BasketId;
        Console.WriteLine($"Basket created: {basketId}");
        await Task.CompletedTask;
    }
}