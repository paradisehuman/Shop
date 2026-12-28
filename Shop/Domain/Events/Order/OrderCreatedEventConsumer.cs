using Shop.Domain.Contracts;

namespace Shop.Domain.Events.Order;

public class OrderCreatedEventConsumer(IInbox inbox, IOrderEmails emails) : IdempotentConsumer<OrderCreatedEvent>(inbox)
{
    protected override Task HandleOnce(OrderCreatedEvent message) => emails.SendConfirmationAsync(message.OrderId);
}
