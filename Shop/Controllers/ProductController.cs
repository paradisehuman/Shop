using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Shop.Application.Contracts;
using Shop.Infrastructure.Identity;

namespace Shop.Controllers;

[ApiController]
[Route("api/[controller]")]
public class ProductController(IProductService productService) : ControllerBase
{
    [Authorize(Roles = Roles.Admin)]
    [HttpPost]
    public async Task<ActionResult<CreatedIdResponse>> AddProduct(CreateProductRequest request)
    {
        var id = await productService.CreateProductAsync(request.Picture, request.Title,
            request.Description, request.Price, request.Stock);
        return Ok(new CreatedIdResponse(id));
    }
}