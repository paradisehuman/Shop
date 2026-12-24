using Shop.Domain.Contracts;

namespace Shop.Domain.Events.Basket;

public class DiscountAppliedEventConsumer(IInbox inbox) : IdempotentConsumer<DiscountAppliedEvent>(inbox)
{
    protected override async Task HandleOnce(DiscountAppliedEvent message)
    {
        var basket = message.Basket;
        var discount = message.Discount;
        Console.WriteLine($"Discount '{discount.Title}' applied to basket {basket.Id}");
        await Task.CompletedTask;
    }
}