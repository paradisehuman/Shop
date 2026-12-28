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
    public async Task<IActionResult> Checkout(CheckoutRequest request)
    {
        await checkoutService.CheckoutAsync(request.BasketId, User.GetCustomerId(), request.Address.ToAddress(),
            request.ExpectedTotal);

        return Ok("Purchase completed and discount for next purchase granted.");
    }
}