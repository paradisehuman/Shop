using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Shop.Domain.Contracts;
using Shop.Domain.Entities;
using Shop.Infrastructure.DataAccess;
using Shop.Infrastructure.Options;

namespace Shop.Infrastructure.Email;

public class OrderEmails(ShopDbContext dbContext, IOptions<EmailOptions> options) : IOrderEmails
{
    public async Task SendConfirmationAsync(Guid orderId)
    {
        var order = await dbContext.Orders.AsNoTracking().Include(o => o.Items).SingleAsync(o => o.Id == orderId);
        var email = await dbContext.Users
            .Where(a => a.CustomerId == order.CustomerId && a.EmailConfirmed)
            .Select(a => a.Email)
            .SingleOrDefaultAsync();
        if (email is null) return;

        var number = order.Id.ToString()[..8]; // like on the page with the orders
        dbContext.Emails.Add(new EmailMessage(email, $"Your order {number} at Shop",
            $"""
             Hello,

             thank you for your purchase. This is your order {number}:

             {string.Join(Environment.NewLine, Lines(order))}

             All your orders are here:
             {options.Value.ShopUrl.TrimEnd('/')}/orders
             """));
        await dbContext.SaveChangesAsync();
    }

    private static IEnumerable<string> Lines(Order order)
    {
        foreach (var item in order.Items)
        {
            yield return $"{item.Quantity} × {item.ProductTitle}: {Money(item.UnitPrice.Value * item.Quantity)}";
        }

        var discount = order.Items.Sum(i => i.UnitPrice.Value * i.Quantity) - order.TotalPrice.Value;
        if (discount > 0) yield return $"Discount: {Money(-discount)}";
        yield return $"Total: {Money(order.TotalPrice.Value)}";
    }

    // Like money.ts in the UI, whatever language the server uses.
    private static string Money(decimal amount) => amount.ToString("$#,##0.00;-$#,##0.00", CultureInfo.InvariantCulture);
}
