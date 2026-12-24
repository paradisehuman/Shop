using Shop.Domain.Contracts;

namespace Shop.Domain.Events.Basket;

public class BasketCompletedEventConsumer(IInbox inbox) : IdempotentConsumer<BasketCompletedEvent>(inbox)
{
    protected override async Task HandleOnce(BasketCompletedEvent message)
    {
        var basket = message.Basket;
        Console.WriteLine($"Basket {basket.Id} for customer {basket.CustomerId} has been completed.");
        
        await Task.CompletedTask;
    }
}