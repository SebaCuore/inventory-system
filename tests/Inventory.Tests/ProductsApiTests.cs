using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Inventory.Core;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Inventory.Tests;

public sealed class ProductsApiTests : IDisposable
{
    private readonly string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.json");
    private readonly WebApplicationFactory<Program> factory;

    // 01:00 UTC on the 11th is still 22:00 on the 10th in Argentina.
    private sealed class ArgentinaEvening : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 11, 1, 0, 0, TimeSpan.Zero);

        public override TimeZoneInfo LocalTimeZone { get; } =
            TimeZoneInfo.CreateCustomTimeZone("ART", TimeSpan.FromHours(-3), "ART", "ART");
    }

    public ProductsApiTests()
    {
        factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ProductsPath", path);
            builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(new ArgentinaEvening()));
        });
    }

    public void Dispose()
    {
        factory.Dispose();
        File.Delete(path);
        File.Delete(path + ".tmp");
    }

    private async Task<HttpClient> ClientWithAsync(params Product[] products)
    {
        var repository = new JsonProductRepository(path);

        foreach (Product product in products)
        {
            await repository.AddAsync(product);
        }

        return factory.CreateClient();
    }

    [Fact]
    public async Task GetProducts_ReturnsEveryProductWithTodaysPriceAndStatus()
    {
        HttpClient client = await ClientWithAsync(
            new Product("Rice", 10m, 5),
            new PerishableProduct("Bread", 10m, 1, new DateOnly(2026, 12, 20)),
            new PerishableProduct("Milk", 10m, 2, new DateOnly(2026, 12, 10)),
            new PerishableProduct("Yogurt", 10m, 3, new DateOnly(2026, 12, 9)));

        JsonElement body = await client.GetFromJsonAsync<JsonElement>("/products");

        // Milk expires on the local today (the 10th): discounted, not expired as it would be in UTC.
        Assert.Equal(
            """[{"name":"Rice","priceToday":10,"stock":5,"expirationDate":null,"status":""},"""
            + """{"name":"Bread","priceToday":10,"stock":1,"expirationDate":"2026-12-20","status":""},"""
            + """{"name":"Milk","priceToday":7.0,"stock":2,"expirationDate":"2026-12-10","status":"Discounted"},"""
            + """{"name":"Yogurt","priceToday":7.0,"stock":3,"expirationDate":"2026-12-09","status":"EXPIRED"}]""",
            body.GetRawText());
    }

    [Fact]
    public async Task GetProduct_ReturnsTheProduct_IgnoringCase()
    {
        HttpClient client = await ClientWithAsync(new Product("Rice", 10m, 5));

        JsonElement body = await client.GetFromJsonAsync<JsonElement>("/products/rice");

        Assert.Equal("""{"name":"Rice","priceToday":10,"stock":5,"expirationDate":null,"status":""}""", body.GetRawText());
    }

    [Fact]
    public async Task GetProduct_UnknownName_Returns404WithProblemDetails()
    {
        HttpClient client = await ClientWithAsync();

        HttpResponseMessage response = await client.GetAsync("/products/Rice");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        JsonElement problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("There is no product named \"Rice\".", problem.GetProperty("detail").GetString());
    }

    [Theory]
    [InlineData("""{"name":"Rice","price":10,"stock":5}""",
        """{"name":"Rice","priceToday":10,"stock":5,"expirationDate":null,"status":""}""")]
    [InlineData("""{"name":"Milk","price":10,"stock":2,"expirationDate":"2026-12-10"}""",
        """{"name":"Milk","priceToday":7.0,"stock":2,"expirationDate":"2026-12-10","status":"Discounted"}""")]
    public async Task PostProduct_AddsTheProduct_AndReturns201(string request, string expected)
    {
        HttpClient client = await ClientWithAsync();

        HttpResponseMessage response = await PostAsync(client, request);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(expected, await response.Content.ReadAsStringAsync());
        Assert.Equal(expected, await client.GetStringAsync(response.Headers.Location));
        Assert.Equal($"[{expected}]", await client.GetStringAsync("/products"));
    }

    [Theory]
    [InlineData("""{"name":" ","price":10,"stock":5}""")]
    [InlineData("""{"name":null,"price":10,"stock":5}""")]
    [InlineData("""{"name":"Rice","price":0,"stock":5}""")]
    [InlineData("""{"name":"Rice","price":10,"stock":-1}""")]
    [InlineData("""{"price":10,"stock":5}""")]
    [InlineData("""{"name":"Rice","stock":5}""")]
    [InlineData("""{"name":"Rice","price":10}""")]
    [InlineData("""{"name":"Rice","price":10,"stock":5,"expirationDate":"soon"}""")]
    [InlineData("not json")]
    [InlineData("null")]
    // These names cannot be written in /products/{name}, so they could never be viewed or removed.
    [InlineData("""{"name":"a/b","price":10,"stock":5}""")]
    [InlineData("""{"name":".","price":10,"stock":5}""")]
    [InlineData("""{"name":" .. ","price":10,"stock":5}""")]
    public async Task PostProduct_InvalidInput_Returns400WithProblemDetails(string request)
    {
        HttpClient client = await ClientWithAsync();

        HttpResponseMessage response = await PostAsync(client, request);

        await AssertProblemAsync(HttpStatusCode.BadRequest, response);
        Assert.Equal("[]", await client.GetStringAsync("/products"));
    }

    [Fact]
    public async Task PostProduct_ExistingName_Returns409WithProblemDetails()
    {
        HttpClient client = await ClientWithAsync(new Product("Rice", 10m, 5));

        HttpResponseMessage response = await PostAsync(client, """{"name":"rice","price":20,"stock":1}""");

        await AssertProblemAsync(HttpStatusCode.Conflict, response);
    }

    [Fact]
    public async Task DeleteProduct_RemovesTheProduct_AndReturns204()
    {
        HttpClient client = await ClientWithAsync(new Product("Rice", 10m, 5));

        HttpResponseMessage response = await client.DeleteAsync("/products/rice");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("[]", await client.GetStringAsync("/products"));
    }

    [Fact]
    public async Task DeleteProduct_UnknownName_Returns404WithProblemDetails()
    {
        HttpClient client = await ClientWithAsync();

        await AssertProblemAsync(HttpStatusCode.NotFound, await client.DeleteAsync("/products/Rice"));
    }

    [Fact]
    public async Task PostSale_LowersTheStockAndSavesIt_AndReturnsTheSaleResult()
    {
        HttpClient client = await ClientWithAsync(new PerishableProduct("Milk", 10m, 5, new DateOnly(2026, 12, 10)));

        HttpResponseMessage response = await PostJsonAsync(client, "/products/milk/sales", """{"quantity":2}""");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("""{"quantity":2,"unitPrice":7.0,"total":14.0,"stock":3}""", await response.Content.ReadAsStringAsync());
        Assert.Equal(3, (await new JsonProductRepository(path).FindByNameAsync("Milk"))!.Stock);
    }

    [Theory]
    [InlineData("Rice", """{"quantity":6}""", HttpStatusCode.Conflict)]
    [InlineData("Yogurt", """{"quantity":1}""", HttpStatusCode.Conflict)]
    [InlineData("Beans", """{"quantity":1}""", HttpStatusCode.NotFound)]
    [InlineData("Beans", """{"quantity":0}""", HttpStatusCode.NotFound)]
    [InlineData("Rice", """{"quantity":0}""", HttpStatusCode.BadRequest)]
    [InlineData("Rice", """{"quantity":-1}""", HttpStatusCode.BadRequest)]
    [InlineData("Rice", "{}", HttpStatusCode.BadRequest)]
    public async Task PostSale_Rejected_ReturnsProblemDetails_AndKeepsTheStock(string name, string request, HttpStatusCode expected)
    {
        HttpClient client = await ClientWithAsync(
            new Product("Rice", 10m, 5),
            new PerishableProduct("Yogurt", 10m, 5, new DateOnly(2026, 12, 9)));

        await AssertProblemAsync(expected, await PostJsonAsync(client, $"/products/{name}/sales", request));
        Assert.All(await new JsonProductRepository(path).GetAllAsync(), product => Assert.Equal(5, product.Stock));
    }

    [Fact]
    public async Task PostSale_100ParallelSalesOfOneUnitOnStock50_Accepts50AndRejects50()
    {
        for (int round = 0; round < 8; round++)
        {
            // Seed through the API: the server keeps its own in-memory copy after the first request.
            HttpClient client = await ClientWithAsync();
            Assert.Equal(HttpStatusCode.Created, (await PostAsync(client, $$"""{"name":"Rice{{round}}","price":10,"stock":50}""")).StatusCode);

            HttpResponseMessage[] responses = await Task.WhenAll(Enumerable.Range(0, 100).Select(_ =>
                PostJsonAsync(client, $"/products/rice{round}/sales", """{"quantity":1}""")));

            Assert.Equal(50, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
            Assert.Equal(50, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
            // The file must be valid JSON and match the final stock.
            using JsonDocument file = JsonDocument.Parse(await File.ReadAllTextAsync(path));
            Assert.Equal(0, file.RootElement.EnumerateArray().Single(p => p.GetProperty("Name").GetString() == $"Rice{round}").GetProperty("Stock").GetInt32());
            Assert.False(File.Exists(path + ".tmp"));
        }
    }

    [Fact]
    public async Task PostRestock_RaisesTheStockAndSavesIt_AndReturnsTheProduct()
    {
        HttpClient client = await ClientWithAsync(new Product("Rice", 10m, 5));

        HttpResponseMessage response = await PostJsonAsync(client, "/products/rice/restocks", """{"quantity":3}""");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("""{"name":"Rice","priceToday":10,"stock":8,"expirationDate":null,"status":""}""", await response.Content.ReadAsStringAsync());
        Assert.Equal(8, (await new JsonProductRepository(path).FindByNameAsync("Rice"))!.Stock);
    }

    [Theory]
    [InlineData("Beans", """{"quantity":1}""", HttpStatusCode.NotFound)]
    [InlineData("Rice", """{"quantity":0}""", HttpStatusCode.BadRequest)]
    [InlineData("Rice", """{"quantity":-1}""", HttpStatusCode.BadRequest)]
    [InlineData("Rice", """{"quantity":2147483647}""", HttpStatusCode.BadRequest)]
    [InlineData("Rice", "{}", HttpStatusCode.BadRequest)]
    public async Task PostRestock_Rejected_ReturnsProblemDetails_AndKeepsTheStock(string name, string request, HttpStatusCode expected)
    {
        HttpClient client = await ClientWithAsync(new Product("Rice", 10m, 5));

        await AssertProblemAsync(expected, await PostJsonAsync(client, $"/products/{name}/restocks", request));
        Assert.Equal(5, (await new JsonProductRepository(path).FindByNameAsync("Rice"))!.Stock);
    }

    [Fact]
    public async Task OpenApiDocument_ListsSalesAndRestocks()
    {
        HttpClient client = factory.WithWebHostBuilder(builder => builder.UseEnvironment("Development")).CreateClient();

        JsonElement paths = (await client.GetFromJsonAsync<JsonElement>("/openapi/v1.json")).GetProperty("paths");

        Assert.True(paths.GetProperty("/products/{name}/sales").TryGetProperty("post", out _));
        Assert.True(paths.GetProperty("/products/{name}/restocks").TryGetProperty("post", out _));

        foreach (string url in new[] { "/products/{name}/sales", "/products/{name}/restocks" })
        {
            JsonElement post = paths.GetProperty(url).GetProperty("post");
            Assert.Contains(post.GetProperty("parameters").EnumerateArray(), p => p.GetProperty("name").GetString() == "Idempotency-Key");
            Assert.True(post.GetProperty("responses").GetProperty("200").TryGetProperty("content", out _));
        }
    }

    [Fact]
    public async Task PostSale_SameKeyTwice_SellsOnce_AndRepeatsTheResponse()
    {
        HttpClient client = await ClientWithAsync(new Product("Rice", 10m, 5));

        HttpResponseMessage first = await PostWithKeyAsync(client, "/products/Rice/sales", 2, "key-1");
        HttpResponseMessage second = await PostWithKeyAsync(client, "/products/rice/sales", 2, "key-1");

        await AssertSameResponseAsync(first, second);
        Assert.Equal("""{"quantity":2,"unitPrice":10,"total":20,"stock":3}""", await second.Content.ReadAsStringAsync());
        Assert.Equal(3, (await new JsonProductRepository(path).FindByNameAsync("Rice"))!.Stock);
    }

    [Fact]
    public async Task PostSale_SameKeyAfterAnError_RepeatsTheError()
    {
        HttpClient client = await ClientWithAsync(new Product("Rice", 10m, 5));

        HttpResponseMessage first = await PostWithKeyAsync(client, "/products/rice/sales", 6, "key-1");
        await PostJsonAsync(client, "/products/rice/restocks", """{"quantity":5}""");
        HttpResponseMessage second = await PostWithKeyAsync(client, "/products/rice/sales", 6, "key-1");

        Assert.Equal(HttpStatusCode.Conflict, first.StatusCode);
        await AssertSameResponseAsync(first, second);
        Assert.Equal(10, (await new JsonProductRepository(path).FindByNameAsync("Rice"))!.Stock);
    }

    [Fact]
    public async Task PostRestock_SameKeyTwice_RestocksOnce_AndRepeatsTheResponse()
    {
        HttpClient client = await ClientWithAsync(new Product("Rice", 10m, 5));

        HttpResponseMessage first = await PostWithKeyAsync(client, "/products/rice/restocks", 3, "key-1");
        HttpResponseMessage second = await PostWithKeyAsync(client, "/products/rice/restocks", 3, "key-1");

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        await AssertSameResponseAsync(first, second);
        Assert.Equal(8, (await new JsonProductRepository(path).FindByNameAsync("Rice"))!.Stock);
    }

    [Theory]
    [InlineData("/products/beans/sales", 1)]
    [InlineData("/products/rice/sales", 2)]
    [InlineData("/products/rice/restocks", 1)]
    public async Task PostWithAUsedKey_DifferentRequest_Returns422_AndKeepsTheStock(string url, int quantity)
    {
        HttpClient client = await ClientWithAsync(new Product("Rice", 10m, 5), new Product("Beans", 10m, 5));
        await PostWithKeyAsync(client, "/products/rice/sales", 1, "key-1");

        await AssertProblemAsync(HttpStatusCode.UnprocessableEntity, await PostWithKeyAsync(client, url, quantity, "key-1"));

        var repository = new JsonProductRepository(path);
        Assert.Equal(4, (await repository.FindByNameAsync("Rice"))!.Stock);
        Assert.Equal(5, (await repository.FindByNameAsync("Beans"))!.Stock);
    }

    [Fact]
    public async Task PostSale_SameKeyInParallel_SellsOnce()
    {
        HttpClient client = await ClientWithAsync(new Product("Rice", 10m, 50));

        HttpResponseMessage[] responses = await Task.WhenAll(Enumerable.Range(0, 50).Select(_ =>
            PostWithKeyAsync(client, "/products/rice/sales", 1, "key-1")));

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        Assert.Equal(49, (await new JsonProductRepository(path).FindByNameAsync("Rice"))!.Stock);
    }

    [Fact]
    public async Task PostSale_EmptyKey_SellsEveryTime()
    {
        HttpClient client = await ClientWithAsync(new Product("Rice", 10m, 5));

        await PostWithKeyAsync(client, "/products/rice/sales", 1, "");
        await PostWithKeyAsync(client, "/products/rice/sales", 1, "");

        Assert.Equal(3, (await new JsonProductRepository(path).FindByNameAsync("Rice"))!.Stock);
    }

    private static Task<HttpResponseMessage> PostWithKeyAsync(HttpClient client, string url, int quantity, string key)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(new { quantity }) };
        request.Headers.TryAddWithoutValidation("Idempotency-Key", key);
        return client.SendAsync(request);
    }

    private static async Task AssertSameResponseAsync(HttpResponseMessage first, HttpResponseMessage second)
    {
        Assert.Equal(first.StatusCode, second.StatusCode);
        Assert.Equal(first.Content.Headers.ContentType, second.Content.Headers.ContentType);
        Assert.Equal(await first.Content.ReadAsStringAsync(), await second.Content.ReadAsStringAsync());
    }

    private static Task<HttpResponseMessage> PostJsonAsync(HttpClient client, string url, string json) =>
        client.PostAsync(url, new StringContent(json, Encoding.UTF8, "application/json"));

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string json) =>
        PostJsonAsync(client, "/products", json);

    private static async Task AssertProblemAsync(HttpStatusCode expected, HttpResponseMessage response)
    {
        Assert.Equal(expected, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        JsonElement problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal((int)expected, problem.GetProperty("status").GetInt32());
        Assert.False(problem.TryGetProperty("exception", out _), "The response leaks the stack trace.");
    }

    [Theory]
    [InlineData("Development", HttpStatusCode.OK)]
    [InlineData("Production", HttpStatusCode.NotFound)]
    public async Task Swagger_IsServedOnlyInDevelopment(string environment, HttpStatusCode expected)
    {
        HttpClient client = factory.WithWebHostBuilder(builder => builder.UseEnvironment(environment)).CreateClient();

        Assert.Equal(expected, (await client.GetAsync("/swagger/index.html")).StatusCode);
        Assert.Equal(expected, (await client.GetAsync("/openapi/v1.json")).StatusCode);
    }
}
