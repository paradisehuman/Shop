using Shop.Domain.Contracts;

namespace Shop.Domain.Events.Payment;

public class PaymentRefusedEventConsumer(IInbox inbox, IPaymentEmails emails) : IdempotentConsumer<PaymentRefusedEvent>(inbox)
{
    protected override Task HandleOnce(PaymentRefusedEvent message) => emails.SendRefusedAsync(message.PaymentId);
}
