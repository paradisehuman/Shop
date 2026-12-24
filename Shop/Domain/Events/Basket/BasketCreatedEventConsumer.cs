using Rebus.Handlers;

namespace Shop.Domain.Events.Basket;

public class BasketCreatedEventConsumer : IHandleMessages<BasketCreatedEvent>
{
    public async Task Handle(BasketCreatedEvent message)
    {
        var basketId = message.BasketId;
        Console.WriteLine($"Basket created: {basketId}");
        await Task.CompletedTask;
    }
}