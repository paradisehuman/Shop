using Microsoft.AspNetCore.Diagnostics;
using Shop.Domain.Exceptions;

namespace Shop.Infrastructure;

/// <summary>Turns expected errors into 400 and 404 responses. Anything else stays a 500 without details.</summary>
public class ApiExceptionHandler(IProblemDetailsService problemDetails) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        int? status = exception switch
        {
            NotFoundException => StatusCodes.Status404NotFound,
            BusinessRuleException => StatusCodes.Status400BadRequest,
            _ => null
        };
        if (status is null) return false;

        context.Response.StatusCode = status.Value;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = { Status = status, Detail = exception.Message }
        });
    }
}
