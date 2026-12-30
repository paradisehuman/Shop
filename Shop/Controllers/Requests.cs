using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Shop.Domain.Exceptions;
using Shop.Domain.ValueObjects;

namespace Shop.Controllers;

// JsonRequired: a missing value returns 400 instead of silently becoming 0 or an empty id.

public record RegisterRequest(
    [property: JsonRequired] [Required(ErrorMessage = "Enter your first name.")] string FirstName,
    [property: JsonRequired] [EmailAddress(ErrorMessage = "Enter a valid email address."), MaxLength(256)] string Email,
    [property: JsonRequired] [MaxLength(128)] string Password);

public record LoginRequest(
    [property: JsonRequired] string Email,
    [property: JsonRequired] [MaxLength(128)] string Password);

public record ConfirmEmailRequest(
    [property: JsonRequired] Guid AccountId,
    [property: JsonRequired] string Token);

public record ForgotPasswordRequest([property: JsonRequired] string Email);

public record ResetPasswordRequest(
    [property: JsonRequired] Guid AccountId,
    [property: JsonRequired] string Token,
    [property: JsonRequired] [MaxLength(128)] string Password);

public record CreateProductRequest(
    [property: JsonRequired] string Picture,
    [property: JsonRequired] [Required(ErrorMessage = "Enter a title.")] string Title,
    [property: JsonRequired] string Description,
    [property: JsonRequired] decimal Price,
    [property: JsonRequired] int Stock);

public record UpdateProductRequest(
    [property: JsonRequired] string Picture,
    [property: JsonRequired] [Required(ErrorMessage = "Enter a title.")] string Title,
    [property: JsonRequired] string Description,
    [property: JsonRequired] decimal Price);

/// <summary>Adds to the stock, or takes away from it if the change is negative.</summary>
public record ChangeStockRequest([property: JsonRequired] [Range(-1_000_000, 1_000_000)] int Change);

public record PutOnSaleRequest([property: JsonRequired] bool IsOnSale);

public record AddBasketItemRequest(
    [property: JsonRequired] Guid BasketId,
    [property: JsonRequired] Guid ProductId,
    [property: JsonRequired] int Quantity);

/// <summary>The new number, not a change.</summary>
public record ChangeQuantityRequest([property: JsonRequired] int Quantity);

public record CheckoutRequest(
    [property: JsonRequired] Guid BasketId,
    [property: JsonRequired] AddressRequest Address,
    decimal? ExpectedTotal = null);

public record RegisterReturnRequest([property: JsonRequired] IReadOnlyList<ReturnItemRequest> Items);

/// <summary>What of a parcel can be sold again. A product that is left out counts as zero.</summary>
public record ReceiveReturnRequest([property: JsonRequired] IReadOnlyList<ReturnItemRequest> Sellable)
{
    public IReadOnlyDictionary<Guid, int> ToQuantities()
    {
        if (Sellable.DistinctBy(s => s.ProductId).Count() != Sellable.Count)
            throw new BusinessRuleException("List each product only once.");

        return Sellable.ToDictionary(s => s.ProductId, s => s.Quantity);
    }
}

/// <summary>A struct, so that a null in the list returns 400.</summary>
public readonly record struct ReturnItemRequest(
    [property: JsonRequired] Guid ProductId,
    [property: JsonRequired] int Quantity);

public record AddressRequest(
    [property: JsonRequired] [Required(ErrorMessage = "Enter a name.")] string Name,
    [property: JsonRequired] [Required(ErrorMessage = "Enter a street.")] string Street,
    [property: JsonRequired] [Required(ErrorMessage = "Enter a postal code.")] string PostalCode,
    [property: JsonRequired] [Required(ErrorMessage = "Enter a city.")] string City,
    [property: JsonRequired] [Required(ErrorMessage = "Enter a country.")] string Country)
{
    public Address ToAddress() => new(Name, Street, PostalCode, City, Country);
}
