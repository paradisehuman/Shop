using Shop.Domain.Contracts;
using Shop.Domain.Enums;
using Shop.Domain.Events;
using Shop.Domain.Events.Order;
using Shop.Domain.Exceptions;
using Shop.Domain.ValueObjects;

namespace Shop.Domain.Entities;

public class Order : IAggregateRoot, IHasDomainEvents
{
    /// <summary>Counts from shipping, because the shop doesn't know when an order arrives.</summary>
    public static readonly TimeSpan ReturnPeriod = TimeSpan.FromDays(30);

    /// <summary>
    /// If something was missing in a parcel, the shop closes the return, and the customer registers what was really sent. The
    /// normal time can be over by then.
    /// </summary>
    public static readonly TimeSpan TimeAfterClosing = TimeSpan.FromDays(14);

    public Guid Id { get; private set; }
    public Guid CustomerId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public List<OrderItem> Items { get; private set; } = [];
    public Price TotalPrice { get; private set; }

    /// <summary>Null for orders from before the shop asked for it. Those count as shipped.</summary>
    public Address? Address { get; private set; }

    /// <summary>Kept because the prices can't always tell: 5% of a few cents rounds to nothing.</summary>
    public bool UsedDiscount { get; private set; }

    /// <summary>Null for orders from before the shop took payments, and for those that cost nothing.</summary>
    public Payment? Payment { get; private set; }

    /// <summary>An order is being prepared until it is either shipped or cancelled.</summary>
    public DateTimeOffset? ShippedAt { get; private set; }
    public DateTimeOffset? CancelledAt { get; private set; }

    /// <summary>What the customer sends back. What was bought stays as it was.</summary>
    public List<OrderReturn> Returns { get; private set; } = [];

    /// <summary>The last moment to register a return. The parcel may arrive later. Null unless the order is shipped.</summary>
    public DateTimeOffset? ReturnableUntil =>
        Returns.Select(r => r.ClosedAt + TimeAfterClosing).Append(ShippedAt + ReturnPeriod).Max();

    /// <summary>Every item is back in the shop.</summary>
    public bool IsReturned => Items.Count > 0 && Items.All(item =>
        QuantityIn(Returns.Where(r => r.ArrivedAt is not null), item.ProductId) == item.Quantity);

    private readonly List<DomainEvent> _domainEvents = [];

    private Order()
    {
    }

    public Order(Guid customerId, IEnumerable<BasketItem> items, Price totalPrice, Address address,
        bool usedDiscount = false, Payment? payment = null)
    {
        // Set here because OrderCreatedEvent copies the id before the order is saved.
        Id = Guid.NewGuid();
        CustomerId = customerId;
        CreatedAt = DateTimeOffset.UtcNow;
        Items = items.Select(item => new OrderItem(item)).ToList();
        TotalPrice = totalPrice;
        Address = address;
        UsedDiscount = usedDiscount;
        Payment = payment;
        _domainEvents.Add(new OrderCreatedEvent(this));
    }

    /// <summary>The order has left the shop. This can't be undone, because the customer gets an email.</summary>
    public void Ship()
    {
        if (ShippedAt is not null) throw new BusinessRuleException("This order is already shipped.");
        if (CancelledAt is not null) throw new BusinessRuleException("This order is cancelled.");

        ShippedAt = DateTimeOffset.UtcNow;
        _domainEvents.Add(new OrderShippedEvent(this));
    }

    /// <summary>
    /// The money goes back too, so the payment must be loaded. The caller has to return the stock, and the discount that this
    /// purchase gave.
    /// </summary>
    public void Cancel()
    {
        if (CancelledAt is not null) throw new BusinessRuleException("This order is already cancelled.");
        if (ShippedAt is not null) throw new BusinessRuleException("This order is already shipped and can't be cancelled.");

        CancelledAt = DateTimeOffset.UtcNow;
        Payment?.ReturnForCancelledOrder();
        _domainEvents.Add(new OrderCancelledEvent(this));
    }

    public OrderReturn RegisterReturn(IEnumerable<(Guid ProductId, int Quantity)> items, DateTimeOffset now)
    {
        if (ShippedAt is null) throw new BusinessRuleException("Only a shipped order can be returned.");
        if (now > ReturnableUntil) throw new BusinessRuleException($"The {ReturnPeriod.Days} days for returning this order are over.");

        var chosen = items.ToList();
        if (chosen.Count == 0 || chosen.Any(c => c.Quantity <= 0)) throw new BusinessRuleException("Choose at least one item to return.");

        var returned = chosen.GroupBy(c => c.ProductId, c => (long)c.Quantity).Select(c => ReturnItemOf(c.Key, c.Sum())).ToList();
        var orderReturn = new OrderReturn(Id, returned, now);
        Returns.Add(orderReturn);
        _domainEvents.Add(new ReturnRegisteredEvent(orderReturn.Id));
        return orderReturn;
    }

    private ReturnItem ReturnItemOf(Guid productId, long quantity)
    {
        var item = Items.Find(i => i.ProductId == productId) ?? throw new BusinessRuleException("This product is not part of the order.");
        var left = item.Quantity - QuantityIn(Returns.Where(r => r.Counts), productId);
        if (quantity > left) throw new BusinessRuleException($"Only {left} × {item.ProductTitle} can still be returned.");

        return new ReturnItem(item, (int)quantity);
    }

    /// <summary>By the customer, who keeps the items. They can be returned again.</summary>
    public void WithdrawReturn(Guid returnId) => FindReturn(returnId).Withdraw();

    /// <summary>By the admin, if the parcel never comes or is incomplete. No money moves, and the customer can register another return.</summary>
    public void CloseReturn(Guid returnId, DateTimeOffset now) => FindReturn(returnId).Close(now);

    /// <summary>
    /// The parcel is here, and its money goes back, so the payment must be loaded: a missing one looks like an order without a
    /// payment. The caller has to put the items that can be sold again back into stock, and to take back the discount that this
    /// purchase gave once <see cref="IsReturned"/> is true.
    /// </summary>
    /// <param name="sellable">How many of each product can be sold again. The customer gets the money for all of them.</param>
    public OrderReturn ReceiveReturn(Guid returnId, IReadOnlyDictionary<Guid, int> sellable, DateTimeOffset now)
    {
        var orderReturn = FindReturn(returnId);
        orderReturn.Receive(sellable, AmountFor(orderReturn), isPaid: Payment is not null, now);
        _domainEvents.Add(new ReturnArrivedEvent(orderReturn.Id));
        return orderReturn;
    }

    /// <summary>
    /// What was paid for the items of a return. Before it has arrived, this is what it gives if it arrives next: with another
    /// one before it, the rounding can move a cent between them.
    /// </summary>
    public decimal AmountFor(OrderReturn orderReturn)
    {
        if (orderReturn.Status != ReturnStatus.Expected) return orderReturn.Amount?.Value ?? 0;

        var fullPrice = Items.Sum(i => i.UnitPrice.Value * i.Quantity);
        if (fullPrice == 0) return 0;

        // The share of everything that has arrived, minus what earlier returns gave. Rounding each return by itself could add
        // up to more or less than was paid.
        var arrived = Returns.Where(r => r.ArrivedAt is not null).ToList();
        var share = TotalPrice.Value * (arrived.Sum(r => r.Value) + orderReturn.Value) / fullPrice;
        return Math.Round(share, 2, MidpointRounding.AwayFromZero) - arrived.Sum(r => r.Amount!.Value);
    }

    private OrderReturn FindReturn(Guid id) => Returns.Find(r => r.Id == id) ?? throw new NotFoundException("Return not found.");

    private static int QuantityIn(IEnumerable<OrderReturn> returns, Guid productId) =>
        returns.SelectMany(r => r.Items).Where(i => i.ProductId == productId).Sum(i => i.Quantity);

    public IReadOnlyCollection<DomainEvent> DomainEvents => _domainEvents.AsReadOnly();

    public void ClearDomainEvents()
    {
        _domainEvents.Clear();
    }
}