namespace Shop.Domain.Exceptions;

/// <summary>The payment provider doesn't answer. The customer reads the message.</summary>
public class PaymentUnavailableException(string message = PaymentUnavailableException.TryAgain) : Exception(message)
{
    public const string TryAgain = "Payment is not available right now. Please try again.";
}
