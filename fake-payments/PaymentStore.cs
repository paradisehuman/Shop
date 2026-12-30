using System.Text.Json;

namespace FakePayments;

public enum PaymentState { Open, Paid, Closed }

/// <summary>It knows nothing about the customer or what they buy.</summary>
public record Payment(Guid Id, decimal Amount, DateTimeOffset EndsAt, string ReturnUrl, string NotifyUrl)
{
    public DateTimeOffset? PaidAt { get; init; }
    public bool IsClosed { get; init; }

    /// <summary>The full amount went back.</summary>
    public bool IsRefunded { get; init; }

    /// <summary>Parts of the amount that went back, by the ID that the shop has given each. Null in older files.</summary>
    public IReadOnlyDictionary<Guid, decimal>? Refunds { get; init; }

    /// <summary>The shop has confirmed the message about this payment.</summary>
    public bool IsShopTold { get; init; }

    internal PaymentState State => PaidAt is not null ? PaymentState.Paid
        : IsClosed || EndsAt <= DateTimeOffset.UtcNow ? PaymentState.Closed
        : PaymentState.Open;

    internal decimal RefundedAmount => IsRefunded ? Amount : Refunds?.Values.Sum() ?? 0;

    /// <summary>The same ID gives the money back only once. Without a change, the refund is refused.</summary>
    internal Payment RefundPart(Guid refundId, decimal amount) =>
        State == PaymentState.Paid && Refunds?.ContainsKey(refundId) != true && RefundedAmount + amount <= Amount
            ? this with { Refunds = new Dictionary<Guid, decimal>(Refunds ?? new Dictionary<Guid, decimal>()) { [refundId] = amount } }
            : this;
}

/// <summary>
/// Keeps every payment in memory and in a file of its own. One lock guards every change, so a payment can't be paid and
/// closed at the same moment.
/// </summary>
public class PaymentStore
{
    private readonly Lock _lock = new();
    private readonly string _folder;
    private readonly Dictionary<Guid, Payment> _payments = [];

    public PaymentStore(string folder)
    {
        _folder = Directory.CreateDirectory(folder).FullName;
        foreach (var file in Directory.EnumerateFiles(_folder, "*.json"))
        {
            var payment = JsonSerializer.Deserialize<Payment>(File.ReadAllText(file))!;
            _payments.Add(payment.Id, payment);
        }
    }

    /// <summary>Returns the payment that is already there if the ID is known.</summary>
    public Payment Add(Payment payment)
    {
        lock (_lock)
        {
            if (_payments.TryGetValue(payment.Id, out var known)) return known;
            Save(payment);
            return payment;
        }
    }

    public Payment? Find(Guid id)
    {
        lock (_lock) return _payments.GetValueOrDefault(id);
    }

    /// <summary>Returns the payment after the change, or null if the ID is unknown.</summary>
    public Payment? Change(Guid id, Func<Payment, Payment> change)
    {
        lock (_lock)
        {
            if (!_payments.TryGetValue(id, out var payment)) return null;
            var changed = change(payment);
            if (changed != payment) Save(changed);
            return changed;
        }
    }

    /// <summary>Paid since the given time, and the shop has not confirmed it yet.</summary>
    public List<Payment> FindUntold(DateTimeOffset paidSince)
    {
        lock (_lock) return _payments.Values.Where(p => p is { PaidAt: not null, IsShopTold: false } && p.PaidAt > paidSince).ToList();
    }

    // The file comes first: what is only in memory would be lost with the next restart. Moving it into place means that
    // a file is never half written.
    private void Save(Payment payment)
    {
        var file = Path.Combine(_folder, $"{payment.Id}.json");
        File.WriteAllText($"{file}.new", JsonSerializer.Serialize(payment));
        File.Move($"{file}.new", file, overwrite: true);
        _payments[payment.Id] = payment;
    }
}
