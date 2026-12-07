using System.Net;
using System.Net.Http.Json;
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
    [InlineData("Development", HttpStatusCode.OK)]
    [InlineData("Production", HttpStatusCode.NotFound)]
    public async Task Swagger_IsServedOnlyInDevelopment(string environment, HttpStatusCode expected)
    {
        HttpClient client = factory.WithWebHostBuilder(builder => builder.UseEnvironment(environment)).CreateClient();

        Assert.Equal(expected, (await client.GetAsync("/swagger/index.html")).StatusCode);
        Assert.Equal(expected, (await client.GetAsync("/openapi/v1.json")).StatusCode);
    }
}
