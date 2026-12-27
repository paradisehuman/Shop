using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Shop.Application.Contracts;
using Shop.Domain.Entities;
using Shop.Domain.Exceptions;

namespace Shop.Infrastructure.Identity;

public class AccountService(UserManager<Account> users, SignInManager<Account> signIn) : IAccountService
{
    private const string EmailTaken = "This email already has an account. Sign in instead.";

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
}
