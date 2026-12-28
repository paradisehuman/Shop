namespace Shop.Infrastructure.Options;

public class EmailOptions
{
    public string Host { get; set; } = "";
    public int Port { get; set; }

    /// <summary>Only for an email server that needs a sign-in. The connection must be encrypted then.</summary>
    public string? UserName { get; set; }
    public string? Password { get; set; }

    /// <summary>The sender of every email.</summary>
    public string From { get; set; } = "";

    /// <summary>
    /// The address of the UI, for the links in emails. It never comes from a request, because a stranger could make up
    /// the host there and get the link sent to their own site.
    /// </summary>
    public string ShopUrl { get; set; } = "";
}
