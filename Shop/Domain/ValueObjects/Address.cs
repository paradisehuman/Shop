using Shop.Domain.Exceptions;

namespace Shop.Domain.ValueObjects;

/// <summary>Where to send an order. It is personal data, so keep it out of events and logs.</summary>
public class Address
{
    public const int MaxLength = 200;

    public string Name { get; private set; } = null!;
    public string Street { get; private set; } = null!;
    public string PostalCode { get; private set; } = null!;
    public string City { get; private set; } = null!;
    public string Country { get; private set; } = null!;

    private Address()
    {
    }

    public Address(string name, string street, string postalCode, string city, string country)
    {
        Name = Check(name, "name");
        Street = Check(street, "street");
        PostalCode = Check(postalCode, "postal code");
        City = Check(city, "city");
        Country = Check(country, "country");
    }

    /// <summary>EF Core can't track one instance for two entities.</summary>
    public Address Copy() => new(Name, Street, PostalCode, City, Country);

    private static string Check(string value, string part)
    {
        value = value.Trim();
        if (value == "") throw new BusinessRuleException($"Enter a {part}.");
        if (value.Length > MaxLength)
            throw new BusinessRuleException($"The {part} cannot be longer than {MaxLength} characters.");
        return value;
    }
}
