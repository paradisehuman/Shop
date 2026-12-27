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

    public async Task AddItemToBasketAsync(Guid basketId, Guid productId, int quantity)
    {
        var basket = basketRepository.GetById(basketId);
        if (basket == null) throw new NotFoundException("Basket not found.");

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

    public async Task RemoveItemFromBasketAsync(Guid basketId, Guid productId)
    {
        var basket = basketRepository.GetById(basketId);
        if (basket == null) throw new NotFoundException("Basket not found.");
        
        var item = basket.Items.FirstOrDefault(i => i.Product.Id == productId);
        if (item == null) throw new NotFoundException("Item not found in the basket.");

        basket.RemoveItem(productId);
        item.Release();

        await basketRepository.SaveAsync(basket);
    }

    public void ReserveItems(Guid basketId)
    {
        var basket = basketRepository.GetById(basketId);
        if (basket == null) throw new NotFoundException("Basket not found.");

        basket.ReserveItems();
    }

    public void ApplyDiscountToBasket(Guid basketId, Guid customerId)
    {
        var basket = basketRepository.GetById(basketId);
        if (basket == null)
        {
            throw new NotFoundException("Basket not found.");
        }

        var discount = discountRepository.GetActiveByCustomerId(customerId);

        if (discount != null)
        {
            basket.ApplyDiscount(discount);
            discount.MarkAsUsed();
        }
    }

    public async Task CompletePurchase(Guid basketId, Guid customerId)
    {
        var basket = basketRepository.GetById(basketId);
        if (basket == null)
        {
            throw new NotFoundException("Basket not found.");
        }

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

    public Basket? GetBasket(Guid basketId)
    {
        return basketRepository.GetById(basketId);
    }

    public decimal GetBasketTotalPrice(Guid basketId)
    {
        var basket = basketRepository.GetById(basketId);
        if (basket == null)
        {
            throw new NotFoundException("Basket not found.");
        }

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