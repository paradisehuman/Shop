using Microsoft.AspNetCore.Mvc;
using Shop.Application.Contracts;
using Shop.Domain.Entities;

namespace Shop.Controllers;

[ApiController]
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
}