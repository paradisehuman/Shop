using HotChocolate.Execution;
using Shop.Domain.Exceptions;

namespace Shop.GraphQL;

/// <summary>
/// Does for GraphQL what ApiExceptionHandler does for the controllers. GraphQL catches exceptions itself, so they
/// never reach that handler and would not be logged either.
/// </summary>
public class GraphQLErrorFilter(ILogger<GraphQLErrorFilter> logger) : IErrorFilter
{
    public IError OnError(IError error)
    {
        switch (error.Exception)
        {
            case null: // an invalid query, already described by the error
                return error;
            case NotFoundException exception:
                return error.WithMessage(exception.Message).WithCode("NOT_FOUND").WithException(null);
            case NotSignedInException exception:
                return error.WithMessage(exception.Message).WithCode("NOT_SIGNED_IN").WithException(null);
            case NotAllowedException exception:
                return error.WithMessage(exception.Message).WithCode("NOT_ALLOWED").WithException(null);
            default:
                logger.LogError(error.Exception, "GraphQL field {Path} failed", error.Path);
                return error;
        }
    }
}
