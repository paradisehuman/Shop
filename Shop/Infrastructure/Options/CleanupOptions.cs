namespace Shop.Infrastructure.Options;

public class CleanupOptions
{
    /// <summary>How long a basket is kept after its last change.</summary>
    public TimeSpan KeepBaskets { get; set; }

    /// <summary>How long the inbox remembers an event. A repeat that arrives later is handled again.</summary>
    public TimeSpan KeepInbox { get; set; }

    /// <summary>How often to clean up. The first time is this long after the start.</summary>
    public TimeSpan Interval { get; set; }
}
