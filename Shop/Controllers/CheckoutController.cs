using Microsoft.AspNetCore.Mvc;
using Shop.Application.Contracts;

namespace Shop.Controllers;

[ApiController]
public class CheckoutController(ICheckoutService checkoutService) : ControllerBase
{
    [HttpPost("checkout")]
    public async Task<IActionResult> Checkout(CheckoutRequest request)
    {
        await checkoutService.CheckoutAsync(request.BasketId, request.CustomerId);

        return Ok("Purchase completed and discount for next purchase granted.");
    }
}