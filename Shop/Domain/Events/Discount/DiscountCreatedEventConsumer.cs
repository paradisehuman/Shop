using Rebus.Handlers;

namespace Shop.Domain.Events.Discount;

public class DiscountCreatedEventConsumer : IHandleMessages<DiscountCreatedEvent>
{
    public async Task Handle(DiscountCreatedEvent message)
    {
        var discount = message.Discount;
        Console.WriteLine($"New discount created for customer {discount.CustomerId}: {discount.Title}, Value: {discount.Value * 100}%");

        await Task.CompletedTask;
    }
}