namespace Shop.Domain.Enums;

public enum DiscountStatus
{
    Active,
    Used,
    /// <summary>The purchase that gave it was cancelled.</summary>
    TakenBack
}