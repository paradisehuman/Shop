namespace Shop.Infrastructure.Options;

public class BasketReservationOptions
{
    /// <summary>How long a basket keeps its stock after its last change.</summary>
    public TimeSpan Duration { get; set; }

    /// <summary>How often to look for baskets that have passed it.</summary>
    public TimeSpan CheckInterval { get; set; }
}
