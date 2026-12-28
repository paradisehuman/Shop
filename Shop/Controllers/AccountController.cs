using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Shop.Application.Contracts;
using Shop.Infrastructure;

namespace Shop.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AccountController(IAccountService accountService) : ControllerBase
{
    /// <summary>Creates a customer and signs them in.</summary>
    [HttpPost("register")]
    [EnableRateLimiting(RequestLimits.SignIns)]
    public async Task<ActionResult<CreatedIdResponse>> Register(RegisterRequest request)
    {
        var customerId = await accountService.RegisterAsync(request.FirstName, request.Email, request.Password);
        return Ok(new CreatedIdResponse(customerId));
    }

    [HttpPost("login")]
    [EnableRateLimiting(RequestLimits.SignIns)]
    public async Task<IActionResult> Login(LoginRequest request)
    {
        await accountService.SignInAsync(request.Email, request.Password);
        return Ok();
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        await accountService.SignOutAsync();
        return Ok();
    }
}
