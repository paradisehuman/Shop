using Microsoft.AspNetCore.Mvc;
using Shop.Application.Contracts;

namespace Shop.Controllers;

[ApiController]
[Route("api/[controller]")]
public class CustomerController(ICustomerService customerService) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<CreatedIdResponse>> AddCustomer(CreateCustomerRequest request)
    {
        var id = await customerService.CreateCustomerAsync(request.FirstName);
        return Ok(new CreatedIdResponse(id));
    }
}