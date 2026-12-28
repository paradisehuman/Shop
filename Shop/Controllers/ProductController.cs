using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Shop.Application.Contracts;
using Shop.Infrastructure.Identity;

namespace Shop.Controllers;

[ApiController]
[Authorize(Roles = Roles.Admin)]
[Route("api/[controller]")]
public class ProductController(IProductService productService) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<CreatedIdResponse>> AddProduct(CreateProductRequest request)
    {
        var id = await productService.CreateProductAsync(request.Picture, request.Title,
            request.Description, request.Price, request.Stock);
        return Ok(new CreatedIdResponse(id));
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> UpdateProduct(Guid id, UpdateProductRequest request)
    {
        await productService.UpdateProductAsync(id, request.Picture, request.Title, request.Description, request.Price);
        return Ok();
    }

    [HttpPost("{id:guid}/change-stock")]
    public async Task<IActionResult> ChangeStock(Guid id, ChangeStockRequest request)
    {
        await productService.ChangeStockAsync(id, request.Change);
        return Ok();
    }

    [HttpPut("{id:guid}/on-sale")]
    public async Task<IActionResult> PutOnSale(Guid id, PutOnSaleRequest request)
    {
        await productService.PutOnSaleAsync(id, request.IsOnSale);
        return Ok();
    }
}