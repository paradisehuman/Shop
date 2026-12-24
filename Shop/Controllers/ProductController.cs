using Microsoft.AspNetCore.Mvc;
using Shop.Application.Contracts;
using Shop.Domain.Entities;

namespace Shop.Controllers;

[ApiController]
[Route("api/[controller]")]
public class ProductController(IProductService productService) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<CreatedIdResponse>> AddProduct(string picture, string title, string description, decimal price, int stock)
    {
        var id = await productService.CreateProductAsync(picture, title, description, price, stock);
        return Ok(new CreatedIdResponse(id));
    }
}