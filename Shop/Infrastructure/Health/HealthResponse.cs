using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Shop.Infrastructure.Health;

public static class HealthResponse
{
    /// <summary>Everyone can read this, so it has no reasons. They are in the log.</summary>
    public static Task WriteAsync(HttpContext context, HealthReport report) =>
        context.Response.WriteAsJsonAsync(new
        {
            Status = report.Status.ToString(),
            Checks = report.Entries.ToDictionary(e => e.Key, e => e.Value.Status.ToString())
        });
}
