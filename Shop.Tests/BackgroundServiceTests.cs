using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shop.Infrastructure.Baskets;
using Shop.Infrastructure.Cleanup;
using Shop.Infrastructure.Email;
using Shop.Infrastructure.Options;
using Shop.Infrastructure.Outbox;
using Shop.Infrastructure.Payments;

namespace Shop.Tests;

public class BackgroundServiceTests
{
    private static readonly TimeSpan Soon = TimeSpan.FromMilliseconds(1);

    public static TheoryData<string> Services => ["outbox", "baskets", "cleanup", "email", "payment"];

    [Theory]
    [MemberData(nameof(Services))]
    public async Task Stopping_Should_BeQuiet_When_TheDatabaseReportsAnotherErrorThanCancelled(string name)
    {
        // SQL Server sometimes answers a cancelled query with an ordinary error.
        var work = new WorkThatFailsWhenStopped();
        BackgroundService service = name switch
        {
            "outbox" => new OutboxBackgroundService(work, NullLogger<OutboxBackgroundService>.Instance),
            "baskets" => new BasketReleaseBackgroundService(work,
                Options.Create(new BasketReservationOptions { CheckInterval = Soon }), NullLogger<BasketReleaseBackgroundService>.Instance),
            "email" => new EmailBackgroundService(work, NullLogger<EmailBackgroundService>.Instance),
            "payment" => new PaymentBackgroundService(work,
                Options.Create(new PaymentOptions { CheckInterval = Soon, RetryInterval = Soon }), NullLogger<PaymentBackgroundService>.Instance),
            _ => new CleanupBackgroundService(work,
                Options.Create(new CleanupOptions { Interval = Soon }), NullLogger<CleanupBackgroundService>.Instance)
        };

        await service.StartAsync(CancellationToken.None);
        await work.Started.WaitAsync(TimeSpan.FromSeconds(10));
        var stopping = service.StopAsync(CancellationToken.None);
        work.Fail();
        await stopping;

        service.ExecuteTask!.Status.Should().Be(TaskStatus.RanToCompletion);
    }

    private class WorkThatFailsWhenStopped : IServiceScopeFactory
    {
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ManualResetEventSlim _fail = new();

        public Task Started => _started.Task;
        public void Fail() => _fail.Set();

        public IServiceScope CreateScope()
        {
            _started.TrySetResult();
            _fail.Wait(TimeSpan.FromSeconds(10));
            throw new InvalidOperationException("Operation cancelled by user.");
        }
    }
}
