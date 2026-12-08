namespace Inventory.Core;

public class Product
{
    public string Name { get; }
    public decimal Price { get; }
    public int Stock { get; private set; }

    private readonly object stockLock = new();

    public Product(string name, decimal price, int stock)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(price);
        ArgumentOutOfRangeException.ThrowIfNegative(stock);

        Name = name.Trim();
        Price = price;
        Stock = stock;
    }

    public virtual bool CanBeSold(DateOnly today)
    {
        return true;
    }

    public void Sell(int quantity, DateOnly today)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);

        if (!CanBeSold(today))
        {
            throw new InvalidOperationException($"\"{Name}\" cannot be sold.");
        }

        lock (stockLock)
        {
            if (quantity > Stock)
            {
                throw new InvalidOperationException($"Insufficient stock: {Stock} units of \"{Name}\".");
            }

            Stock -= quantity;
        }
    }

    public void Restock(int quantity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);

        lock (stockLock)
        {
            // An overflow would save a negative stock, and the data file would no longer load.
            ArgumentOutOfRangeException.ThrowIfGreaterThan(quantity, int.MaxValue - Stock);
            Stock += quantity;
        }
    }

    public virtual decimal SalePrice(DateOnly today)
    {
        return Price;
    }
}
