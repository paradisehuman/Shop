using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Shop.Domain.Contracts;
using Shop.Domain.Entities;
using Shop.Domain.Enums;
using Shop.Infrastructure.DataAccess;
using Shop.Infrastructure.Options;

namespace Shop.Infrastructure.Email;

public class ReturnEmails(ShopDbContext dbContext, IOptions<EmailOptions> emailOptions, IOptions<ReturnOptions> returnOptions) : IReturnEmails
{
    public Task SendRegisteredAsync(Guid returnId) => SendAsync(returnId, "", (order, parcel, number) =>
    {
        // The event can arrive late, and nobody should send a parcel then.
        if (parcel.Status != ReturnStatus.Expected) return null;

        return
        [
            $"we expect these items from your order {number}:",
            ItemsOf(parcel),
            Join(["Please send them to:", returnOptions.Value.Address]),
            MoneyFor(order, parcel) is { } money ? $"You get {money} back when they arrive." : null
        ];
    });

    public Task SendArrivedAsync(Guid returnId) => SendAsync(returnId, " has arrived", (order, parcel, number) =>
    [
        $"your return for order {number} has arrived:",
        ItemsOf(parcel),
        MoneyFor(order, parcel) is { } money ? $"{money} is on its way back." : null,
        // Other returns can arrive before this email is written, so only the last one says it.
        order is { IsReturned: true, UsedDiscount: false } && order.Returns.All(r => r.ArrivedAt is null || r.ArrivedAt <= parcel.ArrivedAt)
            ? "The 5% off your next purchase came with this order, so it is cancelled too."
            : null
    ]);

    /// <param name="write">Gives null if there is nothing to say any more.</param>
    private async Task SendAsync(Guid returnId, string subject, Func<Order, OrderReturn, string, string?[]?> write)
    {
        var order = await dbContext.Orders.AsNoTracking()
            .Include(o => o.Items).Include(o => o.Payment).Include(o => o.Returns).ThenInclude(r => r.Items)
            .AsSplitQuery()
            .SingleAsync(o => o.Returns.Any(r => r.Id == returnId));
        var email = await dbContext.Users
            .Where(a => a.CustomerId == order.CustomerId && a.EmailConfirmed)
            .Select(a => a.Email)
            .SingleOrDefaultAsync();
        if (email is null) return;

        var number = order.Id.ToString()[..8]; // like on the page with the orders
        if (write(order, order.Returns.Single(r => r.Id == returnId), number) is not { } text) return;

        string?[] parts = ["Hello,", .. text, Join(["All your orders are here:", $"{emailOptions.Value.ShopUrl.TrimEnd('/')}/orders"])];
        dbContext.Emails.Add(new EmailMessage(email, $"Your return for order {number}{subject}",
            string.Join(Environment.NewLine + Environment.NewLine, parts.Where(p => p is not null))));
        await dbContext.SaveChangesAsync();
    }

    /// <summary>Null if there is no money to give back.</summary>
    private static string? MoneyFor(Order order, OrderReturn parcel) =>
        order.Payment is not null && order.AmountFor(parcel) is > 0 and var amount ? OrderEmails.Money(amount) : null;

    private static string ItemsOf(OrderReturn parcel) => Join(parcel.Items.Select(i => $"{i.Quantity} × {i.ProductTitle}"));

    private static string Join(IEnumerable<string> lines) => string.Join(Environment.NewLine, lines);
}
