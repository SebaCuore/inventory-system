using System.Globalization;
using System.Net.Http.Json;
using System.Text;

namespace Inventory.ConsoleApp;

class Program
{
    private const string ServerUrl = "http://localhost:5080";

    private const int TimeoutSeconds = 10;

    private static readonly HttpClient http = new()
    {
        BaseAddress = new Uri(ServerUrl),
        Timeout = TimeSpan.FromSeconds(TimeoutSeconds)
    };

    static async Task Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        bool exit = false;

        while (!exit)
        {
            ShowMenu();

            try
            {
                switch (ConsoleInput.ReadLine())
                {
                    case "1":
                        await AddProduct();
                        break;
                    case "2":
                        await UpdateStock();
                        break;
                    case "3":
                        await ShowProducts();
                        break;
                    case "4":
                        await RemoveProduct();
                        break;
                    case "5":
                        exit = true;
                        break;
                    default:
                        Console.WriteLine("Invalid option. Choose a number from 1 to 5.");
                        break;
                }
            }
            catch (HttpRequestException)
            {
                Console.WriteLine($"Cannot reach the API at {ServerUrl}. Is it running?");
            }
            // HttpClient.Timeout throws TaskCanceledException. The server may still finish the request.
            catch (TaskCanceledException)
            {
                Console.WriteLine($"The API did not answer in {TimeoutSeconds} seconds. The operation may or may not have happened: check with \"3. View all products\" before you try again.");
            }
        }
    }

    static void ShowMenu()
    {
        Console.WriteLine();
        Console.WriteLine("=== INVENTORY MANAGEMENT ===");
        Console.WriteLine("1. Add product");
        Console.WriteLine("2. Update stock");
        Console.WriteLine("3. View all products");
        Console.WriteLine("4. Remove product");
        Console.WriteLine("5. Exit");
        Console.Write("Choose an option: ");
    }

    static async Task AddProduct()
    {
        string name = ConsoleInput.ReadText("Name: ");
        decimal price = ConsoleInput.ReadDecimal("Price: ");
        int stock = ConsoleInput.ReadInteger("Initial stock: ", 0);
        DateOnly? expiration = ConsoleInput.ReadYesNo("Is it perishable?")
            ? ConsoleInput.ReadDate("Expiration date (dd/mm/yyyy): ")
            : null;

        using HttpResponseMessage response = await http.PostAsJsonAsync("/products", new NewProductRequest(name, price, stock, expiration));

        if (await IsSuccess(response))
        {
            Console.WriteLine($"Product \"{name}\" added.");
        }
    }

    static async Task UpdateStock()
    {
        string name = ConsoleInput.ReadText("Name of the product: ");
        Console.Write("1. Sale  2. Restock: ");

        switch (ConsoleInput.ReadLine())
        {
            case "1":
                await RegisterSale(name);
                break;
            case "2":
                await RegisterRestock(name);
                break;
            default:
                Console.WriteLine("Invalid type. Choose 1 or 2.");
                break;
        }
    }

    static async Task RegisterSale(string name)
    {
        int quantity = ConsoleInput.ReadInteger("Quantity sold: ", 1);

        using HttpResponseMessage? response = await PostWithRetry($"/products/{Uri.EscapeDataString(name)}/sales", quantity);

        if (response != null && await IsSuccess(response))
        {
            SaleResponse sale = (await response.Content.ReadFromJsonAsync<SaleResponse>())!;
            Console.WriteLine($"Sale registered: {sale.Quantity} x ${sale.UnitPrice:N2} = ${sale.Total:N2}. Current stock: {sale.Stock}");
        }
    }

    static async Task RegisterRestock(string name)
    {
        int quantity = ConsoleInput.ReadInteger("Quantity restocked: ", 1);

        using HttpResponseMessage? response = await PostWithRetry($"/products/{Uri.EscapeDataString(name)}/restocks", quantity);

        if (response != null && await IsSuccess(response))
        {
            ProductResponse product = (await response.Content.ReadFromJsonAsync<ProductResponse>())!;
            Console.WriteLine($"Restock registered. Current stock: {product.Stock}");
        }
    }

    // Both attempts carry the same key: if the first one reached the server, the retry gets that answer instead of selling twice.
    // Returns null when neither attempt got an answer.
    static async Task<HttpResponseMessage?> PostWithRetry(string url, int quantity)
    {
        string key = Guid.NewGuid().ToString();

        for (int attempt = 1; attempt <= 2; attempt++)
        {
            // A request message can be sent only once, so each attempt builds its own.
            using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(new QuantityRequest(quantity)) };
            request.Headers.Add("Idempotency-Key", key);

            try
            {
                return await http.SendAsync(request);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                if (attempt == 1)
                {
                    Console.WriteLine("No answer. Retrying...");
                }
            }
        }

        Console.WriteLine("The API did not answer after 2 attempts. The operation may or may not have happened: check with \"3. View all products\" before you try again.");
        return null;
    }

    static async Task ShowProducts()
    {
        List<ProductResponse> products = (await http.GetFromJsonAsync<List<ProductResponse>>("/products"))!;

        if (products.Count == 0)
        {
            Console.WriteLine("The inventory is empty.");
            return;
        }

        Console.WriteLine();
        Console.WriteLine($"{"No.",-3} {"Name",-20} {"Price today",12} {"Stock",6} {"Expires",-10} Status");

        for (int i = 0; i < products.Count; i++)
        {
            ProductResponse product = products[i];
            string expires = product.ExpirationDate?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "-";

            Console.WriteLine($"{i + 1,-3} {product.Name,-20} {product.PriceToday,12:N2} {product.Stock,6} {expires,-10} {product.Status}");
        }
    }

    static async Task RemoveProduct()
    {
        string name = ConsoleInput.ReadText("Name of the product to remove: ");

        using HttpResponseMessage response = await http.DeleteAsync($"/products/{Uri.EscapeDataString(name)}");

        if (await IsSuccess(response))
        {
            Console.WriteLine($"Product \"{name}\" removed.");
        }
    }

    // Prints the API's ProblemDetails detail when the request failed.
    static async Task<bool> IsSuccess(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode)
        {
            return true;
        }

        ProblemDetails? problem = null;

        try
        {
            problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        }
        catch (System.Text.Json.JsonException)
        {
            // Not a JSON body: use the fallback below.
        }

        Console.WriteLine(problem?.Detail ?? $"The API returned an error ({(int)response.StatusCode} {response.ReasonPhrase}).");
        return false;
    }
}

// Copies of the API's DTOs: the console does not reference the API or Core.
record ProductResponse(string Name, decimal PriceToday, int Stock, DateOnly? ExpirationDate, string Status);
record NewProductRequest(string Name, decimal Price, int Stock, DateOnly? ExpirationDate = null);
record QuantityRequest(int Quantity);
record SaleResponse(int Quantity, decimal UnitPrice, decimal Total, int Stock);
record ProblemDetails(string? Detail);
