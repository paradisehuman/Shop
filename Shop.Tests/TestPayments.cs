using Shop.Domain.Contracts;
using Shop.Domain.Exceptions;

namespace Shop.Tests;

/// <summary>A payment provider in memory, which the test controls.</summary>
public class TestPayments : IPaymentProvider
{
    private readonly Dictionary<Guid, ProviderPayment> _payments = [];

    public TimeSpan TimeLimit { get; set; } = TimeSpan.FromMinutes(15);
    public bool IsDown { get; set; }
    public bool IsHanging { get; set; }

    /// <summary>The provider has a problem with this payment alone.</summary>
    public Guid? Broken { get; set; }

    /// <summary>Parts of payments that went back, by the ID of the refund.</summary>
    public Dictionary<Guid, (Guid Payment, decimal Amount)> Refunds { get; } = [];

    /// <summary>How often the shop has asked for anything.</summary>
    public int Requests { get; private set; }

    public void Pay(Guid id) => Set(id, _payments[id] with { State = ProviderPaymentState.Paid });
    public void Set(Guid id, ProviderPayment payment) => _payments[id] = payment;

    /// <summary>As if the provider had lost its data, or was never asked for a page.</summary>
    public void Forget(Guid id) => _payments.Remove(id);

    public Task<string> StartAsync(Guid id, decimal amount, DateTimeOffset endsAt)
    {
        Answer();
        _payments.TryAdd(id, new ProviderPayment(ProviderPaymentState.Open, amount));
        return Task.FromResult($"http://payments.test/pay/{id}");
    }

    public Task<ProviderPayment?> GetAsync(Guid id)
    {
        Answer();
        return Task.FromResult(_payments.GetValueOrDefault(id));
    }

    public Task<ProviderPayment?> CloseAsync(Guid id)
    {
        Answer(id);
        if (_payments.GetValueOrDefault(id) is { State: ProviderPaymentState.Open } open)
            Set(id, open with { State = ProviderPaymentState.Closed });
        return Task.FromResult(_payments.GetValueOrDefault(id));
    }

    public Task RefundAsync(Guid id)
    {
        Answer(id);
        return _payments.GetValueOrDefault(id)?.State == ProviderPaymentState.Paid
            ? Task.CompletedTask
            : throw new InvalidOperationException("Not paid.");
    }

    public Task RefundPartAsync(Guid id, Guid refundId, decimal amount)
    {
        Answer(id);
        if (amount <= 0 || _payments.GetValueOrDefault(id)?.State != ProviderPaymentState.Paid) throw new InvalidOperationException("Not possible.");
        Refunds.TryAdd(refundId, (id, amount));
        return Task.CompletedTask;
    }

    public async Task<bool> AnswersAsync(CancellationToken cancellationToken)
    {
        if (!IsHanging) return !IsDown;

        await Task.Delay(Timeout.Infinite, cancellationToken).ContinueWith(_ => { }, CancellationToken.None);
        return false;
    }

    private void Answer(Guid? id = null)
    {
        Requests++;
        if (IsDown || (id is not null && id == Broken)) throw new PaymentUnavailableException();
    }
}
