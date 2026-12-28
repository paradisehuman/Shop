using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Shop.Infrastructure.DataAccess;

namespace Shop.Infrastructure.Health;

/// <summary>
/// An email that is long overdue shows a problem with the email server. One that the server refused is not overdue,
/// because it waits for its next try. The shop can sell without emails, so this is never worse than degraded.
/// </summary>
public class EmailHealthCheck(ShopDbContext dbContext) : IHealthCheck
{
    private static readonly TimeSpan LongWait = TimeSpan.FromMinutes(5);

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var limit = DateTime.UtcNow - LongWait;
        var overdue = await dbContext.Emails.CountAsync(e => e.NextTryOn < limit, cancellationToken);

        return overdue == 0
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Degraded($"{overdue} emails have waited for more than five minutes. Does the email server answer?");
    }
}
