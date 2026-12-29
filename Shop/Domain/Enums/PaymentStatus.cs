namespace Shop.Domain.Enums;

public enum PaymentStatus
{
    /// <summary>The customer may be paying.</summary>
    Open,
    NotPaid,
    /// <summary>Paid, and the order exists.</summary>
    Completed,
    /// <summary>The money has to go back, because there is no order or it is cancelled.</summary>
    Returning,
    Returned
}
