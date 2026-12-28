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
    /// <summary>The price that is held while the item is reserved. Use <see cref="UnitPrice"/> to calculate.</summary>
    [JsonInclude] public Price Price { get; private set; }

    /// <summary>True while the quantity is taken out of the product's stock.</summary>
    [JsonInclude] public bool IsReserved { get; private set; }

    /// <summary>What one costs in this basket: the held price while the item is reserved, and today's price otherwise.</summary>
    [JsonIgnore] public Price UnitPrice => IsReserved ? Price : Product.Price;

    private BasketItem() { }

    public BasketItem(Product product, int quantity)
    {
        Product = product;
        Quantity = quantity;
        HoldTodaysPrice();
    }

    /// <summary>Takes the whole quantity out of stock and holds today's price, unless that was already done.</summary>
    public void Reserve()
    {
        if (IsReserved) return;

        Product.Stock.ReduceStock(Quantity);
        HoldTodaysPrice();
        IsReserved = true;
    }

    /// <summary>Returns the quantity to stock, unless that was already done.</summary>
    public void Release()
    {
        if (!IsReserved) return;

        Product.Stock.IncreaseStock(Quantity);
        IsReserved = false;
    }

    /// <summary>Moves the whole item to today's price.</summary>
    public void IncreaseQuantity(int amount)
    {
        Quantity += amount;
        HoldTodaysPrice();
    }

    // A copy, because EF Core cannot track one Price instance for both the product and the item.
    private void HoldTodaysPrice() => Price = new Price(Product.Price.Value);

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

