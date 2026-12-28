using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Shop.Domain.Entities;
using Shop.Infrastructure.Options;

namespace Shop.Infrastructure.Identity;

/// <summary>Creates the admin from the settings. This is the only way to get one.</summary>
public class AdminSetup(UserManager<Account> users, IOptions<AdminOptions> options, ILogger<AdminSetup> logger)
{
    public async Task RunAsync()
    {
        var (email, password) = (options.Value.Email, options.Value.Password);
        if (string.IsNullOrEmpty(email) && string.IsNullOrEmpty(password)) return;
        if (string.IsNullOrEmpty(email) || string.IsNullOrEmpty(password))
            throw new InvalidOperationException("Set both Admin:Email and Admin:Password, or neither.");

        if (await users.FindByNameAsync(email) is { } existing)
        {
            // Emails are not confirmed, so this may be someone else who registered with the admin's email.
            if (!existing.IsAdmin)
                logger.LogWarning("There is no admin: a customer already uses the email in Admin:Email. Set another one.");
            return;
        }

        // Every account belongs to a customer, so an admin can shop too.
        var admin = new Account { UserName = email, Email = email, IsAdmin = true, Customer = new Customer("Admin") };
        var result = await users.CreateAsync(admin, password);
        if (!result.Succeeded)
            throw new InvalidOperationException(
                "Could not create the account in Admin:Email. " + string.Join(" ", result.Errors.Select(e => e.Description)));
    }
}
