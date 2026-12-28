using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Shop.Infrastructure.DataAccess;

namespace Shop.Infrastructure.Health;

/// <summary>
/// Events are normally sent within a second, so one that waits for long shows a problem with RabbitMQ. The shop can sell
/// without it, so this is never worse than degraded.
/// </summary>
public class EventsHealthCheck(ShopDbContext dbContext) : IHealthCheck
{
    private static readonly TimeSpan LongWait = TimeSpan.FromMinutes(1);

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var limit = DateTime.UtcNow - LongWait;
        var waiting = await dbContext.OutboxMessages.CountAsync(m => m.Error == null && m.OccurredOn < limit, cancellationToken);

        return waiting == 0
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Degraded($"{waiting} events have waited for more than a minute. Is RabbitMQ running?");
    }
}
