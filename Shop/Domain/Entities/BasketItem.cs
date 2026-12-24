using Shop.Domain.Exceptions;
using System.Text.Json.Serialization;
using Shop.Domain.ValueObjects;

namespace Shop.Domain.Entities;

public class BasketItem
{
    [JsonInclude] // the setter is private, so event consumers would otherwise read an empty id
    public Guid Id { get; private set; }
    public Product Product { get; private set; }
    public int Quantity { get; private set; }
    public Price Price { get; private set; }

    private BasketItem() { }

    public BasketItem(Product product, int quantity)
    {
        Product = product;
        Quantity = quantity;
        // Own copy: EF Core cannot track one Price instance for both the product and the item.
        Price = new Price(product.Price.Value);
    }

    public void IncreaseQuantity(int amount)
    {
        Quantity += amount;
    }

    public void DecreaseQuantity(int amount)
    {
        if (Quantity - amount > 0)
        {
            Quantity -= amount;
        }
        else
        {
            throw new BusinessRuleException("Cannot decrease quantity below zero.");
        }
    }
}

