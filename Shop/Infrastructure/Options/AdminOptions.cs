namespace Shop.Infrastructure.Options;

/// <summary>The admin to create at startup. Leave both empty to create none.</summary>
public class AdminOptions
{
    public string? Email { get; set; }
    public string? Password { get; set; }
}
