using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Shop.Domain.Contracts;
using Shop.Infrastructure.DataAccess;
using Shop.Infrastructure.Options;

namespace Shop.Infrastructure.Email;

public class PaymentEmails(ShopDbContext dbContext, IOptions<EmailOptions> options) : IPaymentEmails
{
    public async Task SendRefusedAsync(Guid paymentId)
    {
        var payment = await dbContext.Payments.AsNoTracking().SingleAsync(p => p.Id == paymentId);
        var email = await dbContext.Users
            .Where(a => a.CustomerId == payment.CustomerId && a.EmailConfirmed)
            .Select(a => a.Email)
            .SingleOrDefaultAsync();
        if (email is null) return;

        var amount = OrderEmails.Money(payment.Amount.Value);
        dbContext.Emails.Add(new EmailMessage(email, "Your money is on its way back",
            $"""
             Hello,

             you paid {amount}, but your order couldn't be created. Nothing was bought, and your {amount} is on its way back.

             You can try again here:
             {options.Value.ShopUrl.TrimEnd('/')}/basket
             """.ReplaceLineEndings()));
        await dbContext.SaveChangesAsync();
    }
}
