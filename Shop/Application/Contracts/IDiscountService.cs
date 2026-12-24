namespace Shop.Application.Contracts;

public interface IDiscountService
{
    /// <summary>Adds the discount to the current unit of work without saving it.</summary>
    void ApplyDiscountForNextPurchase(Guid customerId);
}