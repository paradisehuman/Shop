namespace Shop.Application.Contracts;

/// <summary>Takes back items of a shipped order. Someone else's order is reported as not found, like an unknown one.</summary>
public interface IReturnService
{
    /// <summary>The customer will send these items back. Gives the ID of the return.</summary>
    Task<Guid> RegisterAsync(Guid orderId, Guid customerId, IEnumerable<(Guid ProductId, int Quantity)> items);

    /// <summary>The customer keeps the items.</summary>
    Task WithdrawAsync(Guid orderId, Guid customerId, Guid returnId);

    /// <summary>For the admin: the parcel never came.</summary>
    Task CloseAsync(Guid orderId, Guid returnId);

    /// <summary>
    /// For the admin: the parcel is here. The customer gets the money for everything in it. If nothing of the order is left,
    /// the discount that the purchase gave is taken back.
    /// </summary>
    /// <param name="sellable">How many of each product go back into stock. One that is missing counts as zero.</param>
    Task ReceiveAsync(Guid orderId, Guid returnId, IReadOnlyDictionary<Guid, int> sellable);
}
