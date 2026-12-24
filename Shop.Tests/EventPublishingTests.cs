using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Shop.Domain.Entities;
using Shop.Domain.Events;
using Shop.Domain.ValueObjects;
using Shop.Infrastructure.Contracts;
using Shop.Infrastructure.DataAccess;
using Shop.Infrastructure.Repositories;

namespace Shop.Tests;

public class EventPublishingTests
{
    public static TheoryData<string> Aggregates => ["customer", "product", "basket"];

    [Theory]
    [MemberData(nameof(Aggregates))]
    public async Task Events_Should_BePublishedAfterSave(string aggregate)
    {
        var log = new List<string>();

        await SaveAsync(aggregate, new SaveInterceptor(log, fail: false), new RecordingDispatcher(log));

        log.Should().Equal("saved", "published");
    }

    [Theory]
    [MemberData(nameof(Aggregates))]
    public async Task FailedSave_Should_PublishNothing(string aggregate)
    {
        var log = new List<string>();

        var act = () => SaveAsync(aggregate, new SaveInterceptor(log, fail: true), new RecordingDispatcher(log));

        await act.Should().ThrowAsync<DbUpdateException>();
        log.Should().BeEmpty();
    }

    private static async Task SaveAsync(string aggregate, SaveInterceptor interceptor, IDomainEventDispatcher dispatcher)
    {
        await using var db = new ShopDbContext(new DbContextOptionsBuilder<ShopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .AddInterceptors(interceptor)
            .Options);

        await (aggregate switch
        {
            "customer" => new CustomerRepository(db, dispatcher).SaveAsync(new Customer("Test")),
            "product" => new ProductRepository(db, dispatcher)
                .SaveAsync(new Product("picture", "Product", "Description", new Price(1m), new Stock(1))),
            _ => new BasketRepository(db, dispatcher).SaveAsync(new Basket(Guid.NewGuid()))
        });
    }

    private class SaveInterceptor(List<string> log, bool fail) : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            return fail ? throw new DbUpdateException("Simulated failure") : ValueTask.FromResult(result);
        }

        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
            CancellationToken cancellationToken = default)
        {
            log.Add("saved");
            return ValueTask.FromResult(result);
        }
    }

    private class RecordingDispatcher(List<string> log) : IDomainEventDispatcher
    {
        public Task Dispatch(DomainEvent domainEvent)
        {
            log.Add("published");
            return Task.CompletedTask;
        }
    }
}
