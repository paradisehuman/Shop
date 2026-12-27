using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Shop.Domain.Exceptions;

namespace Shop.Infrastructure.Identity;

/// <summary>Puts the customer's ID into the sign-in cookie, so requests don't have to say who they are for.</summary>
public class AccountClaimsFactory(UserManager<Account> users, IOptions<IdentityOptions> options)
    : UserClaimsPrincipalFactory<Account>(users, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(Account account)
    {
        var identity = await base.GenerateClaimsAsync(account);
        identity.AddClaim(new Claim(CustomerClaim.Type, account.CustomerId.ToString()));
        return identity;
    }
}

public static class CustomerClaim
{
    public const string Type = "customer_id";

    public static bool IsSignedIn(this ClaimsPrincipal user) => user.HasClaim(c => c.Type == Type);

    /// <summary>The signed-in customer. This is the only place a customer ID should come from.</summary>
    public static Guid GetCustomerId(this ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(Type), out var id) ? id : throw new NotSignedInException();
}
