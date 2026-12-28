namespace Shop.Application.Contracts;

public interface ICheckoutService
{
    /// <summary>
    /// With an expected total, nothing is bought if the total is different, because a price or a discount has changed.
    /// </summary>
    Task CheckoutAsync(Guid basketId, Guid customerId, decimal? expectedTotal = null);
}