using Shop.Domain.Exceptions;
using Shop.Application.Contracts;
using Shop.Domain.Contracts;
using Shop.Domain.Entities;
using Shop.Domain.Enums;

namespace Shop.Application.Services;

public class BasketService(
    IBasketRepository basketRepository,
    IProductService productService,
    IDiscountRepository discountRepository,
    IDiscountService discountService,
    ICustomerRepository customerRepository)
    : IBasketService
{
    public async Task<Guid> CreateBasketAsync(Guid customerId)
    {
        if (!await customerRepository.ExistsAsync(customerId)) throw new NotFoundException("Customer not found.");

        var basket = new Basket(customerId);
        await basketRepository.SaveAsync(basket);
        return basket.Id;
    }

    public async Task AddItemToBasketAsync(Guid basketId, Guid customerId, Guid productId, int quantity)
    {
        var basket = GetBasket(basketId, customerId);

        var product = productService.GetById(productId);
        if (product == null) throw new NotFoundException("Product not found.");
        
        // Adding to a released item reserves all of it again, not only the new part.
        var released = basket.Items.FirstOrDefault(i => i.Product.Id == productId && !i.IsReserved)?.Quantity ?? 0;
        if (!product.Stock.IsInStock(quantity + released))
        {
            throw new BusinessRuleException(released == 0
                ? $"Insufficient stock for product {product.Title}"
                : $"Insufficient stock for product {product.Title}: {product.Stock.Quantity} left, and the basket already has {released}.");
        }
        
        // The basket goes first: if it refuses the item, the stock must stay untouched.
        var item = basket.AddItem(product, quantity);
        if (item.IsReserved) product.Stock.ReduceStock(quantity);
        else item.Reserve();

        // Saves the basket and the stock together.
        await basketRepository.SaveAsync(basket);
    }

    public async Task ChangeQuantityAsync(Guid basketId, Guid customerId, Guid productId, int quantity)
    {
        var basket = GetBasket(basketId, customerId);

        basket.ChangeQuantity(productId, quantity);

        // Saves the basket and the stock together.
        await basketRepository.SaveAsync(basket);
    }

    public async Task RemoveItemFromBasketAsync(Guid basketId, Guid customerId, Guid productId)
    {
        var basket = GetBasket(basketId, customerId);
        var item = basket.Items.FirstOrDefault(i => i.Product.Id == productId);
        if (item == null) throw new NotFoundException("Item not found in the basket.");

        basket.RemoveItem(productId);
        item.Release();

        await basketRepository.SaveAsync(basket);
    }

    public void ReserveItems(Guid basketId, Guid customerId)
    {
        GetBasket(basketId, customerId).ReserveItems();
    }

    public void ApplyDiscountToBasket(Guid basketId, Guid customerId)
    {
        var basket = GetBasket(basketId, customerId);

        var discount = discountRepository.GetActiveByCustomerId(customerId);

        if (discount != null)
        {
            basket.ApplyDiscount(discount);
            discount.MarkAsUsed();
        }
    }

    public async Task CompletePurchase(Guid basketId, Guid customerId)
    {
        var basket = GetBasket(basketId, customerId);

        basket.CompletePurchase();
        discountService.ApplyDiscountForNextPurchase(customerId);

        await basketRepository.SaveAsync(basket);
    }

    public async Task ReleaseInactiveBasketAsync(Guid basketId, DateTimeOffset inactiveSince)
    {
        var basket = basketRepository.GetById(basketId);
        if (basket is not { Status: BasketStatus.Active } || basket.LastChangedAt >= inactiveSince) return;

        basket.ReleaseItems();

        // Saves the basket and the stock together.
        await basketRepository.SaveAsync(basket);
    }

    public Basket GetBasket(Guid basketId, Guid customerId)
    {
        var basket = basketRepository.GetById(basketId);

        // Someone else's basket looks like an unknown one, so an ID reveals nothing.
        if (basket == null || basket.CustomerId != customerId) throw new NotFoundException("Basket not found.");

        return basket;
    }

    public Basket? GetOpenBasket(Guid customerId)
    {
        return basketRepository.GetOpenByCustomerId(customerId);
    }

    public decimal GetBasketTotalPrice(Guid basketId, Guid customerId)
    {
        var basket = GetBasket(basketId, customerId);

        var finalPrice = basket.TotalPrice.Value;
        return finalPrice;
    }

    public decimal GetAllDiscountPrices()
    {
        var baskets = basketRepository.GetCompletedBaskets();
        var allDiscountPrices = baskets.Sum(basket => basket.TotalDiscountPrice.Value);
        return allDiscountPrices;
    }
}