using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Shop.Application.Contracts;
using Shop.Infrastructure.Identity;

namespace Shop.Controllers;

[ApiController]
[Authorize]
[Route("api/[controller]")]
public class OrderController(IOrderService orderService) : ControllerBase
{
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<OrderResponse>> GetOrder(Guid id)
    {
        return Ok(OrderResponse.From(await orderService.GetOrderAsync(id, User.GetCustomerId())));
    }

    [HttpGet]
    public async Task<ActionResult<IEnumerable<OrderResponse>>> GetCustomerOrders()
    {
        var orders = await orderService.GetCustomerOrdersAsync(User.GetCustomerId());
        return Ok(orders.Select(OrderResponse.From));
    }

    [HttpPost("{id:guid}/ship")]
    [Authorize(Roles = Roles.Admin)]
    public async Task<IActionResult> Ship(Guid id)
    {
        await orderService.ShipAsync(id);
        return Ok();
    }

    /// <summary>For the customer who bought it, and for the admin.</summary>
    [HttpPost("{id:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid id)
    {
        await orderService.CancelAsync(id, User.IsAdmin() ? null : User.GetCustomerId());
        return Ok();
    }
}
