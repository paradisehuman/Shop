using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Shop.Application.Contracts;
using Shop.Infrastructure;
using Shop.Infrastructure.Identity;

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
    /// <summary>Sends the signed-in customer another link that confirms their email.</summary>
    [HttpPost("send-confirmation")]
    [Authorize]
    public async Task<IActionResult> SendConfirmation()
    {
        await accountService.SendConfirmationAsync(User.GetCustomerId());
        return Ok();
    }

    /// <summary>Takes the values from the emailed link. Needs no sign-in, because it may be opened on another device.</summary>
    [HttpPost("confirm-email")]
    public async Task<IActionResult> ConfirmEmail(ConfirmEmailRequest request)
    {
        await accountService.ConfirmEmailAsync(request.AccountId, request.Token);
        return Ok();
    }

    /// <summary>Sends a link for choosing a new password. The answer is the same for an email without an account.</summary>
    [HttpPost("forgot-password")]
    [EnableRateLimiting(RequestLimits.SignIns)]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordRequest request)
    {
        await accountService.SendPasswordResetAsync(request.Email);
        return Ok();
    }

    /// <summary>Takes the values from the emailed link.</summary>
    [HttpPost("reset-password")]
    [EnableRateLimiting(RequestLimits.SignIns)]
    public async Task<IActionResult> ResetPassword(ResetPasswordRequest request)
    {
        await accountService.ResetPasswordAsync(request.AccountId, request.Token, request.Password);
        return Ok();
    }
}
