using Microsoft.EntityFrameworkCore;
using Shop.Domain.Contracts;
using Shop.Domain.Entities;
using Shop.Domain.Enums;
using Shop.Domain.Exceptions;
using Shop.Infrastructure.DataAccess;

namespace Shop.Infrastructure.Repositories;

public class PaymentRepository(ShopDbContext dbContext) : IPaymentRepository
{
    private const int BatchSize = 50;

    public void Add(Payment payment) => dbContext.Payments.Add(payment);

    public Task<Payment?> FindAsync(Guid id) => dbContext.Payments.FirstOrDefaultAsync(p => p.Id == id);

    public Task<Payment?> GetOpenAsync(Guid customerId) =>
        dbContext.Payments.FirstOrDefaultAsync(p => p.CustomerId == customerId && p.Status == PaymentStatus.Open);

    public Task<List<Payment>> GetReturnedAsync(Guid customerId, DateTimeOffset since) =>
        dbContext.Payments.AsNoTracking()
            .Where(p => p.CustomerId == customerId && (p.Status == PaymentStatus.Returning || p.Status == PaymentStatus.Returned) &&
                        p.ReturningSince >= since && !dbContext.Orders.Any(o => o.Payment!.Id == p.Id))
            .OrderByDescending(p => p.ReturningSince)
            .ToListAsync();

    public Task<bool> HasOrderAsync(Guid id) => dbContext.Orders.AnyAsync(o => o.Payment!.Id == id);

    public Task<List<Guid>> GetOverdueIdsAsync(DateTimeOffset now) =>
        dbContext.Payments
            .Where(p => (p.Status == PaymentStatus.Open && p.EndsAt <= now) || (p.Status == PaymentStatus.NotPaid && p.NextTryOn <= now))
            .OrderBy(p => p.EndsAt).Select(p => p.Id).Take(BatchSize).ToListAsync();

    public Task<List<Guid>> GetIdsToReturnAsync(DateTimeOffset now) =>
        dbContext.Payments.Where(p => p.Status == PaymentStatus.Returning && p.NextTryOn <= now)
            .OrderBy(p => p.NextTryOn).Select(p => p.Id).Take(BatchSize).ToListAsync();

    public async Task SaveAsync(Payment payment)
    {
        var entry = dbContext.Entry(payment);
        // Always writes the row, so its row version also guards a payment that is continued with the same address.
        if (entry.State != EntityState.Added) entry.State = EntityState.Modified;

        try
        {
            await dbContext.SaveChangesAsync();
        }
        catch (DbUpdateException exception) when (exception is not DbUpdateConcurrencyException)
        {
            // The database allows one open payment for each customer. Another request may have just started it.
            StartOver();
            if (await GetOpenAsync(payment.CustomerId) is not { } open || open.Id == payment.Id) throw;

            if (open.BasketId != payment.BasketId) throw new BusinessRuleException(IPaymentRepository.PayingForAnotherBasket);
            throw new DbUpdateConcurrencyException("Another request has started to pay for this basket.", exception);
        }
    }

    public async Task<bool> TrySaveAsync(Payment payment)
    {
        try
        {
            await SaveAsync(payment);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            StartOver();
            return false;
        }
    }

    public void StartOver() => dbContext.ChangeTracker.Clear();
}
