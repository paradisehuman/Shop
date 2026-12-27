using Microsoft.EntityFrameworkCore;
using Shop.Application.Contracts;
using Shop.Domain.Exceptions;
using Shop.Infrastructure.DataAccess;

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
    public IQueryable<ProductView> GetProducts(ShopDbContext dbContext) =>
        dbContext.Products.OrderBy(p => p.Title).ThenBy(p => p.Id).Select(ProductView.Projection);

    public async Task<ProductView?> GetProductAsync(Guid id, ShopDbContext dbContext, CancellationToken cancellationToken) =>
        await dbContext.Products.Where(p => p.Id == id).Select(ProductView.Projection)
            .FirstOrDefaultAsync(cancellationToken) ?? throw new NotFoundException("Product not found.");

    public BasketView? GetBasket(Guid id, IBasketService basketService) =>
        BasketView.From(basketService.GetBasket(id) ?? throw new NotFoundException("Basket not found."));

    public async Task<OrderView?> GetOrderAsync(Guid id, IOrderService orderService) =>
        OrderView.From(await orderService.GetOrderAsync(id));

    public async Task<IEnumerable<OrderView>?> GetOrdersAsync(Guid customerId, IOrderService orderService) =>
        (await orderService.GetCustomerOrdersAsync(customerId)).Select(OrderView.From);

    [GraphQLDescription("The discount the customer's next checkout will use, if there is one.")]
    public DiscountView? GetActiveDiscount(Guid customerId, IDiscountService discountService) =>
        discountService.GetActiveDiscount(customerId) is { } discount ? DiscountView.From(discount) : null;
}
