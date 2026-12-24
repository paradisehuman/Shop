using Microsoft.AspNetCore.Mvc;
using Shop.Application.Contracts;

namespace Shop.Controllers;

[ApiController]
[Route("api/[controller]")]
public class BasketController(IBasketService basketService) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<CreatedIdResponse>> CreateBasket(CreateBasketRequest request)
    {
        var id = await basketService.CreateBasketAsync(request.CustomerId);
        return Ok(new CreatedIdResponse(id));
    }
    
    [HttpPut]
    public async Task<IActionResult> AddItemToBasket(AddBasketItemRequest request)
    {
        await basketService.AddItemToBasketAsync(request.BasketId, request.ProductId, request.Quantity);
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