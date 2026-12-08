using Inventory.Core;

namespace Inventory.Tests;

public class ProductTests
{
    [Fact]
    public void Constructor_WithValidData_StoresData()
    {
        var product = new Product("Milk", 1500m, 10);

        Assert.Equal("Milk", product.Name);
        Assert.Equal(1500m, product.Price);
        Assert.Equal(10, product.Stock);
    }

    [Fact]
    public void Constructor_NameWithSpaces_TrimsThem()
    {
        var product = new Product("  Milk  ", 1500m, 10);

        Assert.Equal("Milk", product.Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_EmptyName_ThrowsArgumentException(string name)
    {
        Assert.Throws<ArgumentException>(() => new Product(name, 1500m, 10));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Constructor_NonPositivePrice_ThrowsArgumentOutOfRangeException(int price)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Product("Milk", price, 10));
    }

    [Fact]
    public void Constructor_NegativeStock_ThrowsArgumentOutOfRangeException()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Product("Milk", 1500m, -1));
    }

    private static readonly DateOnly Today = new(2026, 12, 1);

    [Fact]
    public void Sell_WithEnoughStock_SubtractsStock()
    {
        var product = new Product("Milk", 1500m, 10);

        product.Sell(3, Today);

        Assert.Equal(7, product.Stock);
    }

    [Fact]
    public void Sell_AllStock_LeavesZero()
    {
        var product = new Product("Milk", 1500m, 10);

        product.Sell(10, Today);

        Assert.Equal(0, product.Stock);
    }

    [Fact]
    public void Sell_MoreThanStock_ThrowsInvalidOperationExceptionAndKeepsStock()
    {
        var product = new Product("Milk", 1500m, 10);

        Assert.Throws<InvalidOperationException>(() => product.Sell(11, Today));
        Assert.Equal(10, product.Stock);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Sell_NonPositiveQuantity_ThrowsArgumentOutOfRangeException(int quantity)
    {
        var product = new Product("Milk", 1500m, 10);

        Assert.Throws<ArgumentOutOfRangeException>(() => product.Sell(quantity, Today));
    }

    [Fact]
    public void Restock_AddsToStock()
    {
        var product = new Product("Milk", 1500m, 10);

        product.Restock(5);

        Assert.Equal(15, product.Stock);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Restock_NonPositiveQuantity_ThrowsArgumentOutOfRangeException(int quantity)
    {
        var product = new Product("Milk", 1500m, 10);

        Assert.Throws<ArgumentOutOfRangeException>(() => product.Restock(quantity));
    }

    [Fact]
    public void Restock_AboveIntMaxValue_ThrowsArgumentOutOfRangeExceptionAndKeepsStock()
    {
        var product = new Product("Milk", 1500m, 10);

        Assert.Throws<ArgumentOutOfRangeException>(() => product.Restock(int.MaxValue - 9));
        Assert.Equal(10, product.Stock);
    }

    [Fact]
    public void CanBeSold_RegularProduct_IsAlwaysTrue()
    {
        var product = new Product("Milk", 1500m, 10);

        Assert.True(product.CanBeSold(Today));
    }

    [Fact]
    public void SalePrice_RegularProduct_IsItsPrice()
    {
        var product = new Product("Milk", 1500m, 10);

        Assert.Equal(1500m, product.SalePrice(Today));
    }

    [Fact]
    public void Sell_ParallelSales_NeverDriveStockBelowZero()
    {
        for (int round = 0; round < 20; round++)
        {
            var product = new Product("Milk", 1500m, 50);
            int accepted = 0;
            int rejected = 0;

            Parallel.For(0, 100, new ParallelOptions { MaxDegreeOfParallelism = 16 }, _ =>
            {
                try
                {
                    product.Sell(1, Today);
                    Interlocked.Increment(ref accepted);
                }
                catch (InvalidOperationException)
                {
                    Interlocked.Increment(ref rejected);
                }
            });

            Assert.Equal(50, accepted);
            Assert.Equal(50, rejected);
            Assert.Equal(0, product.Stock);
        }
    }
}
