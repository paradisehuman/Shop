using System.Text.Json.Serialization;

namespace Shop.Controllers;

// JsonRequired: a missing value returns 400 instead of silently becoming 0 or an empty id.

public record CreateCustomerRequest([property: JsonRequired] string FirstName);

public record CreateProductRequest(
    [property: JsonRequired] string Picture,
    [property: JsonRequired] string Title,
    [property: JsonRequired] string Description,
    [property: JsonRequired] decimal Price,
    [property: JsonRequired] int Stock);

public record CreateBasketRequest([property: JsonRequired] Guid CustomerId);

public record AddBasketItemRequest(
    [property: JsonRequired] Guid BasketId,
    [property: JsonRequired] Guid ProductId,
    [property: JsonRequired] int Quantity);

public record CheckoutRequest(
    [property: JsonRequired] Guid BasketId,
    [property: JsonRequired] Guid CustomerId);
