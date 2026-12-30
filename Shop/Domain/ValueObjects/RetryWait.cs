namespace Shop.Domain.ValueObjects;

/// <summary>How long to wait before the payment provider is asked for the same thing again.</summary>
public static class RetryWait
{
    private static readonly TimeSpan Shortest = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan Longest = TimeSpan.FromHours(1);

    /// <summary>Waits as long as it has waited so far, within limits.</summary>
    public static DateTimeOffset NextTry(DateTimeOffset since, DateTimeOffset now)
    {
        var waited = now - since;
        return now + (waited < Shortest ? Shortest : waited > Longest ? Longest : waited);
    }
}
