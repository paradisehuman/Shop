using Rebus.Handlers;

namespace Shop.Domain.Events.Basket;

public class DiscountAppliedEventConsumer : IHandleMessages<DiscountAppliedEvent>
{
    public async Task Handle(DiscountAppliedEvent message)
    {
        var basket = message.Basket;
        var discount = message.Discount;
        Console.WriteLine($"Discount '{discount.Title}' applied to basket {basket.Id}");
        await Task.CompletedTask;
    }
}