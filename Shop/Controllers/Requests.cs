using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Shop.Controllers;

// JsonRequired: a missing value returns 400 instead of silently becoming 0 or an empty id.

public record RegisterRequest(
    [property: JsonRequired] [Required(ErrorMessage = "Enter your first name.")] string FirstName,
    [property: JsonRequired] [EmailAddress(ErrorMessage = "Enter a valid email address."), MaxLength(256)] string Email,
    [property: JsonRequired] [MaxLength(128)] string Password);

public record LoginRequest(
    [property: JsonRequired] string Email,
    [property: JsonRequired] [MaxLength(128)] string Password);

public record CreateProductRequest(
    [property: JsonRequired] string Picture,
    [property: JsonRequired] string Title,
    [property: JsonRequired] string Description,
    [property: JsonRequired] decimal Price,
    [property: JsonRequired] int Stock);

public record AddBasketItemRequest(
    [property: JsonRequired] Guid BasketId,
    [property: JsonRequired] Guid ProductId,
    [property: JsonRequired] int Quantity);

public record CheckoutRequest([property: JsonRequired] Guid BasketId);
