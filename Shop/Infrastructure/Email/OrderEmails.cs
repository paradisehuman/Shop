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
    public Task SendConfirmationAsync(Guid orderId) => SendAsync(orderId, "at Shop", (order, number) =>
    [
        $"thank you for your purchase. This is your order {number}:",
        Join(LinesWithPrices(order)),
        AddressOf(order, "We will send it to:")
    ]);

    public Task SendShippedAsync(Guid orderId) => SendAsync(orderId, "is on its way", (order, number) =>
    [
        $"your order {number} is on its way:",
        Join(order.Items.Select(NameOf)),
        AddressOf(order, "We sent it to:")
    ]);

    public Task SendCancelledAsync(Guid orderId) => SendAsync(orderId, "is cancelled", (order, number) =>
    [
        $"your order {number} is cancelled. We will not send:",
        Join(order.Items.Select(NameOf)),
        order.Payment is null ? null : $"You paid {Money(order.Payment.Amount.Value)}, and all of it is on its way back.",
        order.UsedDiscount ? null : "The 5% off your next purchase came with this order, so it is cancelled too."
    ]);

    private async Task SendAsync(Guid orderId, string subject, Func<Order, string, string?[]> write)
    {
        var order = await dbContext.Orders.AsNoTracking().Include(o => o.Items).Include(o => o.Payment).SingleAsync(o => o.Id == orderId);
        var email = await dbContext.Users
            .Where(a => a.CustomerId == order.CustomerId && a.EmailConfirmed)
            .Select(a => a.Email)
            .SingleOrDefaultAsync();
        if (email is null) return;

        var number = order.Id.ToString()[..8]; // like on the page with the orders
        string?[] parts =
        [
            "Hello,", .. write(order, number), Join(["All your orders are here:", $"{options.Value.ShopUrl.TrimEnd('/')}/orders"])
        ];
        dbContext.Emails.Add(new EmailMessage(email, $"Your order {number} {subject}",
            string.Join(Environment.NewLine + Environment.NewLine, parts.Where(p => p is not null))));
        await dbContext.SaveChangesAsync();
    }

    private static string Join(IEnumerable<string> lines) => string.Join(Environment.NewLine, lines);

    private static IEnumerable<string> LinesWithPrices(Order order)
    {
        foreach (var item in order.Items)
        {
            yield return $"{NameOf(item)}: {Money(item.UnitPrice.Value * item.Quantity)}";
        }

        var discount = order.Items.Sum(i => i.UnitPrice.Value * i.Quantity) - order.TotalPrice.Value;
        if (discount > 0) yield return $"Discount: {Money(-discount)}";
        yield return $"Total: {Money(order.TotalPrice.Value)}";
        if (order.Payment is not null) yield return $"Paid: {Money(order.Payment.Amount.Value)}";
    }

    private static string NameOf(OrderItem item) => $"{item.Quantity} × {item.ProductTitle}";

    /// <summary>Null for orders from before the shop asked for an address.</summary>
    private static string? AddressOf(Order order, string title) => order.Address is { } to
        ? Join([title, to.Name, to.Street, $"{to.PostalCode} {to.City}", to.Country])
        : null;

    // Like money.ts in the UI, whatever language the server uses.
    internal static string Money(decimal amount) => amount.ToString("$#,##0.00;-$#,##0.00", CultureInfo.InvariantCulture);
}
