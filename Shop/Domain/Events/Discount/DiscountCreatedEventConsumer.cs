using Shop.Domain.Contracts;

namespace Shop.Domain.Events.Discount;

public class DiscountCreatedEventConsumer(IInbox inbox) : IdempotentConsumer<DiscountCreatedEvent>(inbox)
{
    protected override async Task HandleOnce(DiscountCreatedEvent message)
    {
        var discount = message.Discount;
        Console.WriteLine($"New discount created for customer {discount.CustomerId}: {discount.Title}, Value: {discount.Value * 100}%");

        await Task.CompletedTask;
    }
}