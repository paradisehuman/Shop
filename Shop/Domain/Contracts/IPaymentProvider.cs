using Shop.Domain.Exceptions;

namespace Shop.Domain.Contracts;

/// <summary>
/// Takes the money. The shop believes only what it reads here, and gives only what is in the parameters: nothing about the
/// customer or what they buy. Every method except AnswersAsync throws <see cref="PaymentUnavailableException"/> if the
/// provider doesn't answer.
/// </summary>
public interface IPaymentProvider
{
    /// <summary>How long a payment page works.</summary>
    TimeSpan TimeLimit { get; }

    /// <summary>The address of the payment page. The same ID gives the same page.</summary>
    Task<string> StartAsync(Guid id, decimal amount, DateTimeOffset endsAt);

    /// <summary>Null if the provider doesn't know the payment. The same goes for CloseAsync.</summary>
    Task<ProviderPayment?> GetAsync(Guid id);

    /// <summary>Closes it unless it is paid, and says which of the two it is.</summary>
    Task<ProviderPayment?> CloseAsync(Guid id);

    /// <summary>Gives the full amount back. Repeating this is safe.</summary>
    Task RefundAsync(Guid id);

    /// <summary>Gives part of the amount back. Repeating this with the same refund ID is safe.</summary>
    Task RefundPartAsync(Guid id, Guid refundId, decimal amount);

    Task<bool> AnswersAsync(CancellationToken cancellationToken);
}

public record ProviderPayment(ProviderPaymentState State, decimal Amount);

public enum ProviderPaymentState { Open, Paid, Closed }
