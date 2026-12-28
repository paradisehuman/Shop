using System.Globalization;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Shop.Infrastructure.Identity;
using Shop.Infrastructure.Options;

namespace Shop.Infrastructure;

/// <summary>Keeps one visitor from slowing the shop down for everyone. This API counts only its own requests, in memory.</summary>
public static class RequestLimits
{
    /// <summary>
    /// Signing in, registering and choosing a password cost much more than other requests, because they hash a password.
    /// Asking for a new password sends an email.
    /// </summary>
    public const string SignIns = "sign-ins";

    public static void Configure(RateLimiterOptions limiter)
    {
        limiter.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
            PerMinute(CustomerOrAddress(context), Options(context).RequestsPerMinute));
        limiter.AddPolicy(SignIns, context => PerMinute(Address(context), Options(context).SignInsPerMinute));
        limiter.OnRejected = RefuseAsync;
    }

    private static RateLimitPartition<string> PerMinute(string who, int limit) =>
        RateLimitPartition.GetFixedWindowLimiter(who, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = limit,
            Window = TimeSpan.FromMinutes(1)
        });

    // Customers have their own limit, because several can share an address, for example in an office.
    private static string CustomerOrAddress(HttpContext context) =>
        context.User.IsSignedIn() ? context.User.GetCustomerId().ToString() : Address(context);

    private static string Address(HttpContext context) => context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    private static RequestLimitsOptions Options(HttpContext context) =>
        context.RequestServices.GetRequiredService<IOptions<RequestLimitsOptions>>().Value;

    private static async ValueTask RefuseAsync(OnRejectedContext refused, CancellationToken cancellationToken)
    {
        var response = refused.HttpContext.Response;
        response.StatusCode = StatusCodes.Status429TooManyRequests;
        if (refused.Lease.TryGetMetadata(MetadataName.RetryAfter, out var wait))
        {
            response.Headers.RetryAfter = Math.Ceiling(wait.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        }

        await refused.HttpContext.RequestServices.GetRequiredService<IProblemDetailsService>().TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = refused.HttpContext,
            ProblemDetails = { Status = response.StatusCode, Detail = "Too many requests. Please try again in a minute." }
        });
    }
}
