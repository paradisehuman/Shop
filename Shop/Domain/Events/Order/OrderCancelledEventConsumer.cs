using Shop.Domain.Contracts;

namespace Shop.Domain.Events.Order;

public class OrderCancelledEventConsumer(IInbox inbox, IOrderEmails emails) : IdempotentConsumer<OrderCancelledEvent>(inbox)
{
    protected override Task HandleOnce(OrderCancelledEvent message) => emails.SendCancelledAsync(message.OrderId);
}
