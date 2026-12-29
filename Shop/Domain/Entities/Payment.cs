using Shop.Domain.Contracts;
using Shop.Domain.Enums;
using Shop.Domain.Events;
using Shop.Domain.Events.Payment;
using Shop.Domain.ValueObjects;

namespace Shop.Domain.Entities;

/// <summary>
/// One try to pay for a basket. A step that doesn't fit the status is a mistake in the code and not the customer's, so it
/// throws no BusinessRuleException.
/// </summary>
public class Payment : IAggregateRoot, IHasDomainEvents
{
    private static readonly TimeSpan ShortestWait = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan LongestWait = TimeSpan.FromHours(1);

    /// <summary>The provider knows the payment by this ID too.</summary>
    public Guid Id { get; private set; }
    public Guid CustomerId { get; private set; }

    /// <summary>The basket may already be deleted: a payment is kept for longer.</summary>
    public Guid BasketId { get; private set; }
    public Price Amount { get; private set; } = null!;

    /// <summary>For the order. It is personal data, so it goes as soon as the order has its own copy, or there will be none.</summary>
    public Address? Address { get; private set; }
    public PaymentStatus Status { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>When the provider closes the payment page.</summary>
    public DateTimeOffset EndsAt { get; private set; }

    /// <summary>Since when the money has to go back.</summary>
    public DateTimeOffset? ReturningSince { get; private set; }

    /// <summary>When to ask the provider for it, or whether an unpaid payment was paid after all. Null if there is nothing to ask.</summary>
    public DateTimeOffset? NextTryOn { get; private set; }

    private readonly List<DomainEvent> _domainEvents = [];

    private Payment()
    {
    }

    public Payment(Guid customerId, Guid basketId, Price amount, Address address, DateTimeOffset endsAt)
    {
        // Set here because PaymentRefusedEvent copies the id.
        Id = Guid.NewGuid();
        CustomerId = customerId;
        BasketId = basketId;
        Amount = amount;
        Address = address;
        Status = PaymentStatus.Open;
        CreatedAt = DateTimeOffset.UtcNow;
        EndsAt = endsAt;
    }

    /// <summary>The customer has checked out the same basket again.</summary>
    public void ChangeAddress(Address address)
    {
        Expect(PaymentStatus.Open);
        Address = address;
    }

    /// <summary>Paid, and the order is saved together with this.</summary>
    public void Complete()
    {
        Expect(PaymentStatus.Open);
        Status = PaymentStatus.Completed;
        Address = null;
    }

    /// <summary>Nobody has paid. The address stays for the checkout form until the cleanup deletes the payment.</summary>
    /// <param name="isCertain">
    /// False if the provider didn't say so itself. It may still get the request for a page, and somebody may pay there. So it
    /// has to be asked again when nobody can pay any more.
    /// </param>
    public void EndUnpaid(bool isCertain)
    {
        Expect(PaymentStatus.Open);
        Status = PaymentStatus.NotPaid;
        if (!isCertain) NextTryOn = EndsAt;
    }

    /// <summary>The provider was asked again, after the time was over.</summary>
    public void ConfirmUnpaid()
    {
        Expect(PaymentStatus.NotPaid);
        NextTryOn = null;
    }

    /// <summary>Paid, but there will be no order. That can also turn out after the shop has given the payment up.</summary>
    public void Refuse()
    {
        Expect(PaymentStatus.Open, PaymentStatus.NotPaid);
        Address = null;
        StartReturning();
        _domainEvents.Add(new PaymentRefusedEvent(this));
    }

    /// <summary>Only Order.Cancel calls this. It raises no event, because the one about the order is enough.</summary>
    public void ReturnForCancelledOrder()
    {
        Expect(PaymentStatus.Completed);
        StartReturning();
    }

    private void StartReturning()
    {
        Status = PaymentStatus.Returning;
        ReturningSince = NextTryOn = DateTimeOffset.UtcNow;
    }

    /// <summary>Waits as long as it has waited so far, within limits.</summary>
    public void TryReturnLater(DateTimeOffset now)
    {
        Expect(PaymentStatus.Returning);
        var waited = now - ReturningSince!.Value;
        NextTryOn = now + (waited < ShortestWait ? ShortestWait : waited > LongestWait ? LongestWait : waited);
    }

    public void ConfirmReturned()
    {
        Expect(PaymentStatus.Returning);
        Status = PaymentStatus.Returned;
        NextTryOn = null;
    }

    private void Expect(params PaymentStatus[] allowed)
    {
        if (!allowed.Contains(Status)) throw new InvalidOperationException($"Payment {Id} is already {Status}.");
    }

    public IReadOnlyCollection<DomainEvent> DomainEvents => _domainEvents.AsReadOnly();

    public void ClearDomainEvents()
    {
        _domainEvents.Clear();
    }
}
