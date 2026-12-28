namespace Shop.Infrastructure.Options;

public class RequestLimitsOptions
{
    /// <summary>For everything about signing in together, from one address. See RequestLimits.SignIns.</summary>
    public int SignInsPerMinute { get; set; }

    /// <summary>For all requests of one customer, or from one address for visitors.</summary>
    public int RequestsPerMinute { get; set; }
}
