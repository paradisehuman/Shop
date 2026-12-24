using Microsoft.AspNetCore.Mvc;
using Shop.Application.Contracts;

namespace Shop.Controllers;

[ApiController]
[Route("api/[controller]")]
public class BasketController(IBasketService basketService) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<CreatedIdResponse>> CreateBasket(Guid customerId)
    {
        var id = await basketService.CreateBasketAsync(customerId);
        return Ok(new CreatedIdResponse(id));
    }
    
    [HttpPut]
    public async Task<IActionResult> AddItemToBasket(Guid basketId, Guid productId, int quantity)
    {
        await basketService.AddItemToBasketAsync(basketId, productId, quantity);
        return Ok();
    }
    
    [HttpDelete]
    public async Task<IActionResult> RemoveItemFromBasket(Guid basketId, Guid productId)
    {
        await basketService.RemoveItemFromBasketAsync(basketId, productId);
        return Ok();
    }

    [HttpGet("get-basket-total-price")]
    public ActionResult<decimal> GetBasketTotal(Guid basketId)
    {
        return Ok(basketService.GetBasketTotalPrice(basketId));
    }
    
    [HttpGet("get-all-discounted-prices")]
    public ActionResult<decimal> GetAllDiscountPrices()
    {
        return Ok(basketService.GetAllDiscountPrices());
    }
}