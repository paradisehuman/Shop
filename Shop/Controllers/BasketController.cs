using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Shop.Application.Contracts;
using Shop.Infrastructure.Identity;

namespace Shop.Controllers;

[ApiController]
[Authorize]
[Route("api/[controller]")]
public class BasketController(IBasketService basketService) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<CreatedIdResponse>> CreateBasket()
    {
        var id = await basketService.CreateBasketAsync(User.GetCustomerId());
        return Ok(new CreatedIdResponse(id));
    }
    
    [HttpPut]
    public async Task<IActionResult> AddItemToBasket(AddBasketItemRequest request)
    {
        await basketService.AddItemToBasketAsync(request.BasketId, User.GetCustomerId(), request.ProductId, request.Quantity);
        return Ok();
    }
    
    [HttpPut("{basketId:guid}/items/{productId:guid}")]
    public async Task<IActionResult> ChangeQuantity(Guid basketId, Guid productId, ChangeQuantityRequest request)
    {
        await basketService.ChangeQuantityAsync(basketId, User.GetCustomerId(), productId, request.Quantity);
        return Ok();
    }

    [HttpDelete]
    public async Task<IActionResult> RemoveItemFromBasket(Guid basketId, Guid productId)
    {
        await basketService.RemoveItemFromBasketAsync(basketId, User.GetCustomerId(), productId);
        return Ok();
    }

    [HttpGet("get-basket-total-price")]
    public ActionResult<decimal> GetBasketTotal(Guid basketId)
    {
        return Ok(basketService.GetBasketTotalPrice(basketId, User.GetCustomerId()));
    }
    
    [Authorize(Roles = Roles.Admin)]
    [HttpGet("get-all-discounted-prices")]
    public async Task<ActionResult<decimal>> GetAllDiscountPrices([FromServices] IOrderService orderService)
    {
        return Ok(await orderService.GetDiscountTotalAsync());
    }
}