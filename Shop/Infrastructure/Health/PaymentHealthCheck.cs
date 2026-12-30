using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Shop.Domain.Contracts;
using Shop.Domain.Enums;
using Shop.Infrastructure.DataAccess;

namespace Shop.Infrastructure.Health;

/// <summary>
/// Shows a payment provider that doesn't answer, payments that nobody can finish, and money that should be back with its customer. A restart of the shop
/// helps with neither, so this is never worse than degraded.
/// </summary>
public class PaymentHealthCheck(ShopDbContext dbContext, IPaymentProvider provider) : IHealthCheck
{
    private static readonly TimeSpan LongWait = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan ProviderTimeout = TimeSpan.FromSeconds(2);

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var limit = DateTimeOffset.UtcNow - LongWait;
        var late = await dbContext.Payments.CountAsync(p =>
            (p.Status == PaymentStatus.Returning && p.ReturningSince < limit) ||
            (p.Status == PaymentStatus.Open && p.EndsAt < limit) ||
            (p.Status == PaymentStatus.NotPaid && p.NextTryOn < limit), cancellationToken);
        late += await dbContext.OrderReturns.CountAsync(r => r.Status == ReturnStatus.Refunding && r.ArrivedAt < limit, cancellationToken);
        if (late > 0)
        {
            return HealthCheckResult.Degraded(
                $"{late} payments or returns have waited for more than five minutes for their end, or for their money to go back. Does the payment provider know them?");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ProviderTimeout);
        return await provider.AnswersAsync(timeout.Token)
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Degraded("The payment provider does not answer.");
    }
}
