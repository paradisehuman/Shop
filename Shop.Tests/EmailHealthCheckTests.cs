using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Shop.Infrastructure.DataAccess;
using Shop.Infrastructure.Email;
using Shop.Infrastructure.Health;

namespace Shop.Tests;

public class EmailHealthCheckTests
{
    private readonly ShopDbContext _db = new(new DbContextOptionsBuilder<ShopDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .Options);

    [Theory]
    [InlineData(null, HealthStatus.Healthy)]
    [InlineData(-10, HealthStatus.Healthy)] // refused before, so it waits for its next try
    [InlineData(4, HealthStatus.Healthy)]
    [InlineData(6, HealthStatus.Degraded)]
    public async Task Emails_Should_BeDegraded_When_OneIsLongOverdue(int? minutes, HealthStatus expected)
    {
        if (minutes is not null)
        {
            var email = _db.Emails.Add(new EmailMessage("sara@example.com", "Subject", "Text"));
            email.Property(e => e.NextTryOn).CurrentValue = DateTime.UtcNow.AddMinutes(-minutes.Value);
            await _db.SaveChangesAsync();
        }

        var result = await new EmailHealthCheck(_db).CheckHealthAsync(new HealthCheckContext());

        result.Status.Should().Be(expected);
    }
}
