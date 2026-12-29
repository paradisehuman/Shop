using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Shop.Application.Contracts;
using Shop.Domain.Entities;
using Shop.Infrastructure.Identity;

namespace Shop.Controllers;

[ApiController]
[Authorize]
[Route("api/[controller]")]
public class PaymentController(IPaymentService paymentService) : ControllerBase
{
    /// <summary>For the customer who comes back from the payment page.</summary>
    [HttpPost("{id:guid}/check")]
    public async Task<ActionResult<PaymentResponse>> Check(Guid id) =>
        Ok(PaymentResponse.From(await paymentService.CheckAsync(id, User.GetCustomerId())));

    [HttpPost("{id:guid}/stop")]
    public async Task<ActionResult<PaymentResponse>> Stop(Guid id) =>
        Ok(PaymentResponse.From(await paymentService.StopAsync(id, User.GetCustomerId())));

    /// <summary>
    /// For the payment provider, which has no sign-in here. Anyone can call this, but all it does is to ask the provider.
    /// </summary>
    [HttpPost("{id:guid}/notify")]
    [AllowAnonymous]
    public async Task<IActionResult> Notify(Guid id)
    {
        await paymentService.HandleMessageAsync(id);
        return NoContent();
    }
}

/// <param name="Status">open, notPaid, completed, returning or returned.</param>
public record PaymentResponse(string Status)
{
    public static PaymentResponse From(Payment payment) => new(JsonNamingPolicy.CamelCase.ConvertName(payment.Status.ToString()));
}
