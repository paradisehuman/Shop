using Microsoft.Extensions.Diagnostics.HealthChecks;
using Shop.Infrastructure.DataAccess;

namespace Shop.Infrastructure.Health;

public class DatabaseHealthCheck(ShopDbContext dbContext) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        await dbContext.Database.CanConnectAsync(cancellationToken)
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("The database can't be reached.");
}
