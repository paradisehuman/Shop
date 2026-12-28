using Microsoft.AspNetCore.Identity;
using Shop.Domain.Entities;

namespace Shop.Infrastructure.Identity;

/// <summary>How a customer signs in. The shop itself only knows the customer.</summary>
public class Account : IdentityUser<Guid>
{
    public Guid CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    /// <summary>Admins manage the shop. Only <see cref="AdminSetup"/> creates them.</summary>
    public bool IsAdmin { get; set; }
}
