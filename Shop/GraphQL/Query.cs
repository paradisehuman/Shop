using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Shop.Application.Contracts;
using Shop.Domain.Enums;
using Shop.Domain.Exceptions;
using Shop.Infrastructure.DataAccess;
using Shop.Infrastructure.Identity;
using Shop.Infrastructure.Options;

namespace Shop.GraphQL;

/// <summary>
/// The read side of the API. Changes stay in the controllers: several mutations in one GraphQL request could share
/// a DbContext, and one save would then store what a failed mutation left behind.
/// </summary>
public class Query
{
    // The results are nullable so that one unknown ID gives an error for its own field and keeps the rest of the response.

    // Paging needs an IQueryable, so this reads the DbContext directly. The ID keeps the order stable for equal titles.
    [UsePaging]
    [GraphQLDescription("The products that are on sale.")]
    public IQueryable<ProductView> GetProducts(ShopDbContext dbContext) =>
        dbContext.Products.Where(p => p.IsOnSale).OrderBy(p => p.Title).ThenBy(p => p.Id).Select(ProductView.Projection);

    [UsePaging]
    [GraphQLDescription("For the admin: every product, on sale or not.")]
    public IQueryable<ProductView> GetAllProducts(ClaimsPrincipal user, ShopDbContext dbContext)
    {
        user.RequireAdmin();
        return dbContext.Products.OrderBy(p => p.Title).ThenBy(p => p.Id).Select(ProductView.Projection);
    }

    [GraphQLDescription("A product that is on sale. The admin can read the others too.")]
    public async Task<ProductView?> GetProductAsync(Guid id, ClaimsPrincipal user, ShopDbContext dbContext,
        CancellationToken cancellationToken)
    {
        var isAdmin = user.IsAdmin();
        return await dbContext.Products.Where(p => p.Id == id && (p.IsOnSale || isAdmin)).Select(ProductView.Projection)
            .FirstOrDefaultAsync(cancellationToken) ?? throw new NotFoundException("Product not found.");
    }

    [GraphQLDescription("For the admin: the total of all discounts so far, without cancelled orders.")]
    public async Task<decimal?> GetDiscountTotalAsync(ClaimsPrincipal user, IOrderService orderService)
    {
        user.RequireAdmin();
        return await orderService.GetDiscountTotalAsync();
    }

    [UsePaging]
    [GraphQLDescription("For the admin: the orders that still have to be sent, the oldest first.")]
    public IQueryable<OrderView> GetOrdersToShip(ClaimsPrincipal user, ShopDbContext dbContext)
    {
        user.RequireAdmin();
        return dbContext.Orders.Where(o => o.ShippedAt == null && o.CancelledAt == null).OrderBy(o => o.CreatedAt).ThenBy(o => o.Id)
            .Select(OrderView.Projection);
    }

    [UsePaging]
    [GraphQLDescription("For the admin: the returns whose parcel has not arrived, the oldest first.")]
    public IQueryable<ReturnToReceiveView> GetReturnsToReceive(ClaimsPrincipal user, ShopDbContext dbContext)
    {
        user.RequireAdmin();
        return dbContext.OrderReturns.Where(r => r.Status == ReturnStatus.Expected).OrderBy(r => r.CreatedAt).ThenBy(r => r.Id)
            .Select(ReturnToReceiveView.Projection);
    }

    [GraphQLDescription("Where customers send their returns.")]
    public string? GetReturnAddress(IOptions<ReturnOptions> options) => options.Value.Address;

    [GraphQLDescription("The signed-in customer, or null.")]
    public async Task<AccountView?> GetMeAsync(ClaimsPrincipal user, ShopDbContext dbContext, CancellationToken cancellationToken)
    {
        if (!user.IsSignedIn()) return null;

        var customerId = user.GetCustomerId();
        var isAdmin = user.IsAdmin(); // from the cookie, like in the controllers
        return await dbContext.Users.Where(a => a.CustomerId == customerId)
            .Select(a => new AccountView(a.Customer.FirstName, a.Email!, a.EmailConfirmed, isAdmin))
            .FirstOrDefaultAsync(cancellationToken);
    }

    // The fields below belong to the signed-in customer. Without one, GetCustomerId gives the error NOT_SIGNED_IN.

    public BasketView? GetBasket(Guid id, ClaimsPrincipal user, IBasketService basketService) =>
        BasketView.From(basketService.GetBasket(id, user.GetCustomerId()));

    [GraphQLDescription("The basket the customer is filling, if there is one.")]
    public BasketView? GetOpenBasket(ClaimsPrincipal user, IBasketService basketService) =>
        basketService.GetOpenBasket(user.GetCustomerId()) is { } basket ? BasketView.From(basket) : null;

    public async Task<OrderView?> GetOrderAsync(Guid id, ClaimsPrincipal user, IOrderService orderService) =>
        OrderView.From(await orderService.GetOrderAsync(id, user.GetCustomerId()));

    public async Task<IEnumerable<OrderView>?> GetOrdersAsync(ClaimsPrincipal user, IOrderService orderService) =>
        (await orderService.GetCustomerOrdersAsync(user.GetCustomerId())).Select(OrderView.From);

    public async Task<PaymentView?> GetPaymentAsync(Guid id, ClaimsPrincipal user, IPaymentService paymentService) =>
        PaymentView.From(await paymentService.GetAsync(id, user.GetCustomerId()));

    [GraphQLDescription("The payment that the customer has started and not finished, if there is one.")]
    public async Task<PaymentView?> GetOpenPaymentAsync(ClaimsPrincipal user, IPaymentService paymentService) =>
        await paymentService.GetOpenAsync(user.GetCustomerId()) is { } payment ? PaymentView.From(payment) : null;

    [GraphQLDescription("Payments of the last 30 days that gave no order, so that their money went back or is on its way.")]
    public async Task<IEnumerable<PaymentView>?> GetReturnedPaymentsAsync(ClaimsPrincipal user, IPaymentService paymentService) =>
        (await paymentService.GetReturnedAsync(user.GetCustomerId())).Select(PaymentView.From);

    [GraphQLDescription("The IDs of the products that the customer gets an email about when they are back.")]
    public async Task<IEnumerable<Guid>?> GetStockRemindersAsync(ClaimsPrincipal user, IStockReminderService stockReminderService) =>
        await stockReminderService.GetProductIdsAsync(user.GetCustomerId());

    [GraphQLDescription("The discount the customer's next checkout will use, if there is one.")]
    public DiscountView? GetActiveDiscount(ClaimsPrincipal user, IDiscountService discountService) =>
        discountService.GetActiveDiscount(user.GetCustomerId()) is { } discount ? DiscountView.From(discount) : null;
}
