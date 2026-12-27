using Shop.Domain.Entities;

namespace Shop.Application.Contracts;

public interface IDiscountService
{
    /// <summary>Adds the discount to the current unit of work without saving it.</summary>
    void ApplyDiscountForNextPurchase(Guid customerId);
    /// <summary>The discount the customer's next checkout will use, if there is one.</summary>
    Discount? GetActiveDiscount(Guid customerId);
}