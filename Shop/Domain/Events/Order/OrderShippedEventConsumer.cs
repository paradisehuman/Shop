using Shop.Domain.Contracts;

namespace Shop.Domain.Events.Order;

public class OrderShippedEventConsumer(IInbox inbox, IOrderEmails emails) : IdempotentConsumer<OrderShippedEvent>(inbox)
{
    protected override Task HandleOnce(OrderShippedEvent message) => emails.SendShippedAsync(message.OrderId);
}
