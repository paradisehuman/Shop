using AwesomeAssertions;
using HotChocolate;
using Microsoft.Extensions.Logging;
using Moq;
using Shop.GraphQL;

namespace Shop.Tests;

public class GraphQLErrorFilterTests
{
    [Fact]
    public void UnexpectedError_Should_BeLogged_And_KeepItsGeneralMessage()
    {
        var logger = new Mock<ILogger<GraphQLErrorFilter>>();
        var exception = new InvalidOperationException("internal detail");
        var error = ErrorBuilder.New().SetMessage("Unexpected Execution Error").SetException(exception).Build();

        var result = new GraphQLErrorFilter(logger.Object).OnError(error);

        result.Message.Should().Be("Unexpected Execution Error");
        logger.Verify(l => l.Log(LogLevel.Error, It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(), exception,
            It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once);
    }
}
