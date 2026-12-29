namespace Shop.Infrastructure.Options;

public class PaymentOptions
{
    /// <summary>Where the API reaches the payment provider.</summary>
    public string Url { get; set; } = "";
    public string Key { get; set; } = "";

    /// <summary>Where the provider reaches this API, to tell it about payments.</summary>
    public string NotifyUrl { get; set; } = "";

    /// <summary>How long the payment page works.</summary>
    public TimeSpan TimeLimit { get; set; }

    /// <summary>How often to look for payments whose time is over, and for money that has to go back.</summary>
    public TimeSpan CheckInterval { get; set; }

    /// <summary>The same while the provider doesn't answer. Longer, so that this does not fill the log.</summary>
    public TimeSpan RetryInterval { get; set; }
}
