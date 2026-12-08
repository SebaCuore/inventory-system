using System.Text.Json;

namespace Inventory.Core;

// shortcut: not thread-safe (see issue #28); the API serializes every call with InventoryGate. UpdateAsync cannot roll back a failed save,
// because Product.Sell/Restock have already changed the object.
public class JsonProductRepository : IProductRepository
{
    private readonly string path;
    private readonly InMemoryProductRepository inner = new();
    private bool loaded;

    // A null ExpirationDate means a regular product.
    private record ProductRecord(string Name, decimal Price, int Stock, DateOnly? ExpirationDate);

    public JsonProductRepository(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        this.path = path;
    }

    public async Task AddAsync(Product product)
    {
        await LoadAsync();
        await inner.AddAsync(product);

        try
        {
            await SaveAsync();
        }
        catch
        {
            await inner.RemoveAsync(product.Name);
            throw;
        }
    }

    public async Task<Product?> FindByNameAsync(string name)
    {
        await LoadAsync();
        return await inner.FindByNameAsync(name);
    }

    public async Task<IReadOnlyList<Product>> GetAllAsync()
    {
        await LoadAsync();
        return await inner.GetAllAsync();
    }

    public async Task<bool> RemoveAsync(string name)
    {
        await LoadAsync();
        Product? product = await inner.FindByNameAsync(name);

        if (product == null)
        {
            return false;
        }

        await inner.RemoveAsync(name);

        try
        {
            await SaveAsync();
        }
        catch
        {
            await inner.AddAsync(product); // shortcut: re-added at the end, so in-memory order may change; only matters if order is ever shown after a failure
            throw;
        }

        return true;
    }

    public async Task UpdateAsync(Product product)
    {
        await LoadAsync();

        if (!ReferenceEquals(await inner.FindByNameAsync(product.Name), product))
        {
            throw new InvalidOperationException($"Product \"{product.Name}\" is not stored in this repository.");
        }

        await SaveAsync();
    }

    private async Task LoadAsync()
    {
        if (loaded)
        {
            return;
        }

        if (File.Exists(path))
        {
            string json = await File.ReadAllTextAsync(path);

            if (!string.IsNullOrWhiteSpace(json))
            {
                List<ProductRecord> records;

                try
                {
                    records = JsonSerializer.Deserialize<List<ProductRecord>>(json)
                        ?? throw new InvalidDataException($"Cannot read {path}");
                }
                catch (JsonException ex)
                {
                    throw new InvalidDataException($"Cannot read {path}", ex);
                }

                // Validate everything first so a bad record never leaves a half-filled repository.
                var products = new List<Product>();
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                try
                {
                    foreach (ProductRecord? record in records)
                    {
                        if (record == null)
                        {
                            throw new InvalidDataException($"Cannot read {path}");
                        }

                        Product product = record.ExpirationDate is DateOnly expiration
                            ? new PerishableProduct(record.Name, record.Price, record.Stock, expiration)
                            : new Product(record.Name, record.Price, record.Stock);

                        if (!names.Add(product.Name))
                        {
                            throw new InvalidDataException($"Cannot read {path}");
                        }

                        products.Add(product);
                    }
                }
                catch (ArgumentException ex)
                {
                    throw new InvalidDataException($"Cannot read {path}", ex);
                }

                foreach (Product product in products)
                {
                    await inner.AddAsync(product);
                }
            }
        }

        loaded = true;
    }

    private async Task SaveAsync()
    {
        IEnumerable<ProductRecord> records = (await inner.GetAllAsync()).Select(p =>
            new ProductRecord(p.Name, p.Price, p.Stock, (p as PerishableProduct)?.ExpirationDate));

        // Write to a temp file first so a failed write never leaves a truncated data file.
        string tmp = path + ".tmp";
        await File.WriteAllTextAsync(tmp, JsonSerializer.Serialize(records));
        File.Move(tmp, path, overwrite: true);
    }
}
