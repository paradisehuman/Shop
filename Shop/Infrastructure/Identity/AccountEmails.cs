using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Shop.Domain.Contracts;
using Shop.Infrastructure.DataAccess;
using Shop.Infrastructure.Email;
using Shop.Infrastructure.Options;

namespace Shop.Infrastructure.Identity;

/// <summary>
/// Writes the emails with links for an account. They never contain the first name: someone could register a stranger's
/// email with an advert as their name, and the shop would send it.
/// </summary>
public class AccountEmails(ShopDbContext dbContext, UserManager<Account> users, IOptions<EmailOptions> options) : IAccountEmails
{
    /// <summary>Between two emails of the same kind, so that nobody can flood an inbox.</summary>
    private static readonly TimeSpan Pause = TimeSpan.FromMinutes(5);

    public async Task<bool> SendConfirmationAsync(Guid customerId)
    {
        var account = await dbContext.Users.SingleOrDefaultAsync(a => a.CustomerId == customerId);
        if (account is null || account.EmailConfirmed) return true;
        if (!await TakeTurnAsync(account, nameof(Account.ConfirmationWrittenAt))) return false;

        await SaveAsync(account, "Confirm your email for Shop",
            $"""
             Hello,

             please confirm that this is your email address:
             {Link("confirm-email", account, await users.GenerateEmailConfirmationTokenAsync(account))}

             The link works for one day. If you didn't create an account at Shop, please ignore this email.
             """);
        return true;
    }

    public async Task SendPasswordResetAsync(string email)
    {
        var account = await users.FindByNameAsync(email.Trim());
        if (account is null || !await TakeTurnAsync(account, nameof(Account.PasswordResetWrittenAt))) return;

        await SaveAsync(account, "Choose a new password for Shop",
            $"""
             Hello,

             someone asked for a new password for your account at Shop. You can choose one here:
             {Link("reset-password", account, await users.GeneratePasswordResetTokenAsync(account))}

             The link works once, for one day. If it wasn't you, please ignore this email: your password stays the same.
             """);
    }

    /// <summary>
    /// One statement checks the time and sets it, so of several requests at once only one gets its turn. If the app stops
    /// before the email is saved, the customer can ask again after the pause.
    /// </summary>
    private async Task<bool> TakeTurnAsync(Account account, string writtenAt)
    {
        var now = DateTimeOffset.UtcNow;
        var limit = now - Pause;
        return await dbContext.Users
            .Where(a => a.Id == account.Id &&
                        (EF.Property<DateTimeOffset?>(a, writtenAt) == null || EF.Property<DateTimeOffset?>(a, writtenAt) <= limit))
            .ExecuteUpdateAsync(set => set.SetProperty(a => EF.Property<DateTimeOffset?>(a, writtenAt), now)) == 1;
    }

    // Browsers don't send what comes after the #, so the token gets into no log.
    private string Link(string page, Account account, string token) =>
        $"{options.Value.ShopUrl.TrimEnd('/')}/{page}#account={account.Id}&token={Uri.EscapeDataString(token)}";

    // To the stored address, and not to what the visitor entered: two spellings can look like the same one.
    private Task SaveAsync(Account account, string subject, string body)
    {
        dbContext.Emails.Add(new EmailMessage(account.Email!, subject, body));
        return dbContext.SaveChangesAsync();
    }
}
