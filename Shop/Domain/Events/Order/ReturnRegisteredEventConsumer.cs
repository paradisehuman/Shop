using Shop.Domain.Contracts;

namespace Shop.Domain.Events.Order;

public class ReturnRegisteredEventConsumer(IInbox inbox, IReturnEmails emails) : IdempotentConsumer<ReturnRegisteredEvent>(inbox)
{
    protected override Task HandleOnce(ReturnRegisteredEvent message) => emails.SendRegisteredAsync(message.ReturnId);
}
