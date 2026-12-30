using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Shop.Application.Contracts;
using Shop.Infrastructure.Identity;

namespace Shop.Controllers;

[ApiController]
[Authorize]
[Route("api/[controller]")]
public class OrderController(IOrderService orderService, IReturnService returnService) : ControllerBase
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

    /// <summary>The customer will send items of a shipped order back.</summary>
    [HttpPost("{id:guid}/returns")]
    public async Task<ActionResult<CreatedIdResponse>> RegisterReturn(Guid id, RegisterReturnRequest request)
    {
        var items = request.Items.Select(i => (i.ProductId, i.Quantity));
        return Ok(new CreatedIdResponse(await returnService.RegisterAsync(id, User.GetCustomerId(), items)));
    }

    /// <summary>The customer keeps the items.</summary>
    [HttpPost("{id:guid}/returns/{returnId:guid}/withdraw")]
    public async Task<IActionResult> WithdrawReturn(Guid id, Guid returnId)
    {
        await returnService.WithdrawAsync(id, User.GetCustomerId(), returnId);
        return Ok();
    }

    /// <summary>The parcel never came.</summary>
    [HttpPost("{id:guid}/returns/{returnId:guid}/close")]
    [Authorize(Roles = Roles.Admin)]
    public async Task<IActionResult> CloseReturn(Guid id, Guid returnId)
    {
        await returnService.CloseAsync(id, returnId);
        return Ok();
    }

    /// <summary>The parcel is here, so the customer gets the money for it.</summary>
    [HttpPost("{id:guid}/returns/{returnId:guid}/arrive")]
    [Authorize(Roles = Roles.Admin)]
    public async Task<IActionResult> ReceiveReturn(Guid id, Guid returnId, ReceiveReturnRequest request)
    {
        await returnService.ReceiveAsync(id, returnId, request.ToQuantities());
        return Ok();
    }
}
