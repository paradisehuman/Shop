namespace Shop.Infrastructure.Options;

public class RequestLimitsOptions
{
    /// <summary>For signing in and registering together, from one address.</summary>
    public int SignInsPerMinute { get; set; }

    /// <summary>For all requests of one customer, or from one address for visitors.</summary>
    public int RequestsPerMinute { get; set; }
}
