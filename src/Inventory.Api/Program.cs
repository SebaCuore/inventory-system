using Inventory.Core;
using Microsoft.AspNetCore.Http.HttpResults;

var builder = WebApplication.CreateBuilder(args);

// Read inside the factory so the tests' ProductsPath setting is already applied.
builder.Services.AddSingleton<IProductRepository>(services =>
    new JsonProductRepository(services.GetRequiredService<IConfiguration>()["ProductsPath"] ?? "products.json"));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddOpenApi();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseSwaggerUI(options => options.SwaggerEndpoint("/openapi/v1.json", "Inventory API"));
}

app.MapGet("/products", async (IProductRepository repository, TimeProvider clock) =>
{
    DateOnly today = Today(clock);
    return (await repository.GetAllAsync()).Select(product => ToResponse(product, today));
});

app.MapGet("/products/{name}", async Task<Results<Ok<ProductResponse>, ProblemHttpResult>> (
    string name, IProductRepository repository, TimeProvider clock) =>
{
    Product? product = await repository.FindByNameAsync(name);

    return product == null
        ? TypedResults.Problem($"There is no product named \"{name}\".", statusCode: StatusCodes.Status404NotFound)
        : TypedResults.Ok(ToResponse(product, Today(clock)));
})
.ProducesProblem(StatusCodes.Status404NotFound);

app.Run();

// The local date, not UTC: in Argentina the UTC date changes at 21:00.
static DateOnly Today(TimeProvider clock) => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);

static ProductResponse ToResponse(Product product, DateOnly today)
{
    decimal priceToday = product.SalePrice(today);
    string status = !product.CanBeSold(today) ? "EXPIRED"
        : priceToday < product.Price ? "Discounted"
        : "";

    return new ProductResponse(product.Name, priceToday, product.Stock, (product as PerishableProduct)?.ExpirationDate, status);
}

record ProductResponse(string Name, decimal PriceToday, int Stock, DateOnly? ExpirationDate, string Status);
