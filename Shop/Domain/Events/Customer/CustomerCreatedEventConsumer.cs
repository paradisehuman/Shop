using Rebus.Handlers;

namespace Shop.Domain.Events.Customer;

public class CustomerCreatedEventConsumer : IHandleMessages<CustomerCreatedEvent>
{
    public async Task Handle(CustomerCreatedEvent message)
    {
        var customer = message.Customer;
        Console.WriteLine($"New customer created: {customer.FirstName}");
        await Task.CompletedTask;
    }
}