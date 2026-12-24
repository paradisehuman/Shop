using Rebus.Handlers;

namespace Shop.Domain.Events.Basket;

public class BasketCompletedEventConsumer : IHandleMessages<BasketCompletedEvent>
{
    public async Task Handle(BasketCompletedEvent message)
    {
        var basket = message.Basket;
        Console.WriteLine($"Basket {basket.Id} for customer {basket.CustomerId} has been completed.");
        
        await Task.CompletedTask;
    }
}