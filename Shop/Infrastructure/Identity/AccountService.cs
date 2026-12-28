using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Shop.Application.Contracts;
using Shop.Domain.Contracts;
using Shop.Domain.Entities;
using Shop.Domain.Exceptions;

namespace Shop.Infrastructure.Identity;

public class AccountService(UserManager<Account> users, SignInManager<Account> signIn, IAccountEmails emails) : IAccountService
{
    private const string EmailTaken = "This email already has an account. Sign in instead.";
    private const string InvalidLink = "This link is not valid any more. Please ask for a new one.";

    public async Task<Guid> RegisterAsync(string firstName, string email, string password)
    {
        email = email.Trim();
        var account = new Account { UserName = email, Email = email, Customer = new Customer(firstName.Trim()) };

        IdentityResult result;
        try
        {
            // Saves the account and its customer together.
            result = await users.CreateAsync(account, password);
        }
        catch (DbUpdateException)
        {
            // Another request may have taken the email after CreateAsync checked it.
            if (await users.FindByNameAsync(email) is null) throw;
            throw new BusinessRuleException(EmailTaken);
        }

        if (!result.Succeeded)
        {
            throw new BusinessRuleException(result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.DuplicateUserName))
                ? EmailTaken
                : string.Join(" ", result.Errors.Select(e => e.Description)));
        }

        await signIn.SignInAsync(account, isPersistent: true);
        return account.CustomerId;
    }

    public async Task SignInAsync(string email, string password)
    {
        var account = await users.FindByNameAsync(email.Trim());
        if (account is null || !(await signIn.CheckPasswordSignInAsync(account, password, lockoutOnFailure: true)).Succeeded)
        {
            // One message for every case, so it doesn't tell which emails have an account.
            throw new BusinessRuleException(
                "Wrong email or password. After five wrong tries, signing in is blocked for five minutes.");
        }

        await signIn.SignInAsync(account, isPersistent: true);
    }

    public Task SignOutAsync() => signIn.SignOutAsync();

    public async Task SendConfirmationAsync(Guid customerId)
    {
        if (!await emails.SendConfirmationAsync(customerId))
            throw new BusinessRuleException(
                "The last link is less than five minutes old. Please look for it in your inbox and your spam folder.");
    }

    public async Task ConfirmEmailAsync(Guid accountId, string token)
    {
        var account = await FindAsync(accountId);
        if (account.EmailConfirmed) return; // a second click, or an older link after choosing a new password

        CheckLink(await users.ConfirmEmailAsync(account, token));
    }

    public Task SendPasswordResetAsync(string email) => emails.SendPasswordResetAsync(email);

    public async Task ResetPasswordAsync(Guid accountId, string token, string password)
    {
        var account = await FindAsync(accountId);

        // ResetPasswordAsync saves these together with the password, and nothing if the link or the password is refused.
        account.EmailConfirmed = true; // the link came through it
        account.LockoutEnd = null;
        account.AccessFailedCount = 0;
        CheckLink(await users.ResetPasswordAsync(account, token, password));

        await signIn.SignOutAsync(); // this browser at once, and the others when their sign-in is checked next
    }

    private async Task<Account> FindAsync(Guid accountId) =>
        await users.FindByIdAsync(accountId.ToString()) ?? throw new BusinessRuleException(InvalidLink);

    private static void CheckLink(IdentityResult result)
    {
        if (result.Succeeded) return;
        if (result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.ConcurrencyFailure))) throw new DbUpdateConcurrencyException();
        throw new BusinessRuleException(result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.InvalidToken))
            ? InvalidLink
            : string.Join(" ", result.Errors.Select(e => e.Description)));
    }
}
