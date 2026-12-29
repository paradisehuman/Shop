using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Shop.Application.Contracts;
using Shop.Infrastructure.Identity;

namespace Shop.Controllers;

[ApiController]
[Authorize]
public class CheckoutController(ICheckoutService checkoutService) : ControllerBase
{
    [HttpPost("checkout")]
    public async Task<ActionResult<CheckoutResponse>> Checkout(CheckoutRequest request)
    {
        var paymentUrl = await checkoutService.CheckoutAsync(request.BasketId, User.GetCustomerId(), request.Address.ToAddress(),
            request.ExpectedTotal);

        return Ok(new CheckoutResponse(paymentUrl));
    }
}

/// <param name="PaymentUrl">Where the customer pays. Null if the order costs nothing and is already created.</param>
public record CheckoutResponse(string? PaymentUrl);
