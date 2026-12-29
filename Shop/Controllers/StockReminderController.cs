using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Shop.Application.Contracts;
using Shop.Infrastructure.Identity;

namespace Shop.Controllers;

/// <summary>An email for the customer when a sold-out product is back. Asking or stopping twice is fine.</summary>
[ApiController]
[Authorize]
[Route("api/Product/{productId:guid}/reminder")]
public class StockReminderController(IStockReminderService stockReminderService) : ControllerBase
{
    [HttpPut]
    public async Task<IActionResult> Ask(Guid productId)
    {
        await stockReminderService.AskAsync(productId, User.GetCustomerId());
        return Ok();
    }

    [HttpDelete]
    public async Task<IActionResult> Stop(Guid productId)
    {
        await stockReminderService.StopAsync(productId, User.GetCustomerId());
        return Ok();
    }
}
