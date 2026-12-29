using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Shop.Domain.Exceptions;

namespace Shop.Infrastructure;

/// <summary>Turns expected errors into 400, 401, 403, 404, 409 and 503 responses. Anything else stays a 500 without details.</summary>
public class ApiExceptionHandler(IProblemDetailsService problemDetails) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        (int Status, string Detail)? error = exception switch
        {
            NotSignedInException => (StatusCodes.Status401Unauthorized, exception.Message),
            NotAllowedException => (StatusCodes.Status403Forbidden, exception.Message),
            NotFoundException => (StatusCodes.Status404NotFound, exception.Message),
            BusinessRuleException => (StatusCodes.Status400BadRequest, exception.Message),
            PaymentUnavailableException => (StatusCodes.Status503ServiceUnavailable, exception.Message),
            DbUpdateConcurrencyException => (StatusCodes.Status409Conflict,
                "Another request changed this data at the same time. Please try again."),
            _ => null
        };
        if (error is null) return false;

        context.Response.StatusCode = error.Value.Status;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = { Status = error.Value.Status, Detail = error.Value.Detail }
        });
    }
}
