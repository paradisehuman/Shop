using Shop.Domain.Contracts;

namespace Shop.Domain.Events.Customer;

public class CustomerCreatedEventConsumer(IInbox inbox, IAccountEmails emails) : IdempotentConsumer<CustomerCreatedEvent>(inbox)
{
    protected override async Task HandleOnce(CustomerCreatedEvent message)
    {
        var customer = message.Customer;
        Console.WriteLine($"New customer created: {customer.FirstName}");
        await emails.SendConfirmationAsync(customer.Id);
    }
}