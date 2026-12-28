using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MimeKit;
using Shop.Infrastructure.DataAccess;
using Shop.Infrastructure.Options;

namespace Shop.Infrastructure.Email;

/// <summary>Sends the emails that wait in the database. It never logs an address.</summary>
public class EmailSender(ShopDbContext dbContext, IOptions<EmailOptions> options, ILogger<EmailSender> logger)
{
    private const int BatchSize = 50;

    /// <summary>The links in emails work for a day. What someone bought is also on the page with their orders.</summary>
    private static readonly TimeSpan GiveUpAfter = TimeSpan.FromDays(1);

    private static readonly TimeSpan FirstWait = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Throws if the email server does not answer, and then nothing has changed. If it refuses one email, only that one waits.
    /// An email is sent again if the app stops between sending and deleting it.
    /// </summary>
    public async Task SendWaitingAsync(CancellationToken cancellationToken = default)
    {
        await DropOldAsync(cancellationToken);

        var now = DateTime.UtcNow;
        var waiting = await dbContext.Emails.AsNoTracking()
            .Where(e => e.NextTryOn <= now)
            .OrderBy(e => e.Id)
            .Take(BatchSize)
            .ToListAsync(cancellationToken);
        if (waiting.Count == 0) return;

        using var server = new SmtpClient();
        server.Timeout = 10_000;
        await ConnectAsync(server, cancellationToken);

        foreach (var email in waiting)
        {
            if (!await TakeAsync(email, cancellationToken)) continue;

            try
            {
                await server.SendAsync(new SmtpSendRequest(Write(email)), cancellationToken);
            }
            catch (Exception exception) when (server.IsConnected && !cancellationToken.IsCancellationRequested)
            {
                // The server still answers, so the problem is this email. Its answer often repeats the address, so only
                // the kind of problem goes into the log.
                logger.LogWarning("Email {Id} was refused ({Reason}) and will be tried again later", email.Id,
                    exception is SmtpCommandException refused ? refused.StatusCode : exception.GetType().Name);
                continue;
            }

            // Not cancelled when the app stops: the email is out, and must not go out again.
            await dbContext.Emails.Where(e => e.Id == email.Id).ExecuteDeleteAsync(CancellationToken.None);
        }

        await server.DisconnectAsync(quit: true, cancellationToken);
    }

    /// <summary>
    /// Moves the next try into the future before sending, so that another copy of the API leaves this email alone. If it
    /// is refused, that is also how long it waits: as long as it has waited so far, and at least a few minutes.
    /// </summary>
    private async Task<bool> TakeAsync(EmailMessage email, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var waited = now - email.CreatedOn;
        var nextTry = now + (waited > FirstWait ? waited : FirstWait);
        return await dbContext.Emails.Where(e => e.Id == email.Id && e.NextTryOn <= now)
            .ExecuteUpdateAsync(set => set.SetProperty(e => e.NextTryOn, nextTry), cancellationToken) == 1;
    }

    private async Task DropOldAsync(CancellationToken cancellationToken)
    {
        var limit = DateTime.UtcNow - GiveUpAfter;
        var dropped = await dbContext.Emails.Where(e => e.CreatedOn < limit).ExecuteDeleteAsync(cancellationToken);
        if (dropped > 0) logger.LogError("Gave up on {Count} emails that could not be sent for a day", dropped);
    }

    private async Task ConnectAsync(SmtpClient server, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var needsSignIn = !string.IsNullOrEmpty(settings.UserName);
        // With a password, an unencrypted connection is refused instead of used.
        var security = !needsSignIn ? SecureSocketOptions.Auto
            : settings.Port == 465 ? SecureSocketOptions.SslOnConnect
            : SecureSocketOptions.StartTls;

        await server.ConnectAsync(settings.Host, settings.Port, security, cancellationToken);
        if (needsSignIn) await server.AuthenticateAsync(settings.UserName, settings.Password ?? "", cancellationToken);
    }

    private MimeMessage Write(EmailMessage email) => new(
        from: [new MailboxAddress("Shop", options.Value.From)],
        to: [new MailboxAddress(null, email.To)],
        email.Subject,
        new TextPart("plain") { Text = email.Body });
}
