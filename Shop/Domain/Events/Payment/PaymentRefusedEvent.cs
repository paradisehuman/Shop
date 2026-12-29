using System.Text.Json.Serialization;

namespace Shop.Domain.Events.Payment;

/// <summary>Someone has paid, but there is no order, so the money goes back.</summary>
public class PaymentRefusedEvent : DomainEvent
{
    public Guid PaymentId { get; }

    public PaymentRefusedEvent(Entities.Payment payment)
    {
        PaymentId = payment.Id;
    }

    [JsonConstructor]
    public PaymentRefusedEvent(Guid paymentId)
    {
        PaymentId = paymentId;
    }
}
