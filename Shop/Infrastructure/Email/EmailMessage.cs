namespace Shop.Infrastructure.Email;

/// <summary>An email waiting to be sent. It is saved with the change it belongs to and deleted once sent.</summary>
public class EmailMessage
{
    public long Id { get; private set; }
    public string To { get; private set; } = null!;
    public string Subject { get; private set; } = null!;
    /// <summary>Plain text.</summary>
    public string Body { get; private set; } = null!;
    public DateTime CreatedOn { get; private set; }
    public DateTime NextTryOn { get; private set; }

    private EmailMessage()
    {
    }

    public EmailMessage(string to, string subject, string body)
    {
        To = to;
        Subject = subject;
        Body = body;
        CreatedOn = DateTime.UtcNow;
        NextTryOn = CreatedOn;
    }
}
