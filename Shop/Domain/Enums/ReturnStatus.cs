namespace Shop.Domain.Enums;

public enum ReturnStatus
{
    /// <summary>The customer has registered it, and the shop waits for the parcel.</summary>
    Expected,
    /// <summary>By the customer.</summary>
    Withdrawn,
    /// <summary>By the admin, for a parcel that never came.</summary>
    Closed,
    /// <summary>The parcel is here, and there is no money to give back.</summary>
    Arrived,
    /// <summary>The parcel is here, and the money has to go back.</summary>
    Refunding,
    Refunded
}
