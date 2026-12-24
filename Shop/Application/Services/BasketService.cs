using Shop.Domain.Exceptions;
using Shop.Application.Contracts;
using Shop.Domain.Contracts;
using Shop.Domain.Entities;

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
        
        if (!product.Stock.IsInStock(quantity))
        {
            throw new BusinessRuleException($"Insufficient stock for product {product.Title}");
        }
        
        // The basket goes first: if it refuses the item, the stock must stay untouched.
        basket.AddItem(product, quantity);

        await productService.ReduceStockAsync(productId, quantity);
        
        await basketRepository.SaveAsync(basket);
    }

    public async Task RemoveItemFromBasketAsync(Guid basketId, Guid productId)
    {
        var basket = basketRepository.GetById(basketId);
        if (basket == null) throw new NotFoundException("Basket not found.");
        
        var item = basket.Items.FirstOrDefault(i => i.Product.Id == productId);
        if (item == null) throw new NotFoundException("Item not found in the basket.");

        basket.RemoveItem(productId);

        await productService.AddStockAsync(productId, item.Quantity);
        
        await basketRepository.SaveAsync(basket);
    }

    public async Task ApplyDiscountToBasket(Guid basketId, Guid customerId)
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

            await basketRepository.SaveAsync(basket!);
            await discountRepository.SaveAsync(discount);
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
        await basketRepository.SaveAsync(basket);

        await discountService.ApplyDiscountForNextPurchase(customerId);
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