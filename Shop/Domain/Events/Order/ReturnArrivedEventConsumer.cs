using Shop.Domain.Contracts;

namespace Shop.Domain.Events.Order;

public class ReturnArrivedEventConsumer(IInbox inbox, IReturnEmails emails) : IdempotentConsumer<ReturnArrivedEvent>(inbox)
{
    protected override Task HandleOnce(ReturnArrivedEvent message) => emails.SendArrivedAsync(message.ReturnId);
}
