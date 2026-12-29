namespace Shop.Domain.Enums;

public enum BasketStatus
{
    Active,
    Completed,
    /// <summary>Locked while the customer may be paying.</summary>
    Paying
}
