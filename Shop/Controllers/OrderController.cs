using Microsoft.AspNetCore.Mvc;
using Shop.Application.Contracts;

namespace Shop.Controllers;

[ApiController]
[Route("api/[controller]")]
public class OrderController(IOrderService orderService) : ControllerBase
{
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<OrderResponse>> GetOrder(Guid id)
    {
        return Ok(OrderResponse.From(await orderService.GetOrderAsync(id)));
    }

    [HttpGet]
    public async Task<ActionResult<IEnumerable<OrderResponse>>> GetCustomerOrders(Guid customerId)
    {
        var orders = await orderService.GetCustomerOrdersAsync(customerId);
        return Ok(orders.Select(OrderResponse.From));
    }
}
