using Inventory.Core;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

var builder = WebApplication.CreateBuilder(args);

// Read inside the factory so the tests' ProductsPath setting is already applied.
builder.Services.AddSingleton<IProductRepository>(services =>
    new JsonProductRepository(services.GetRequiredService<IConfiguration>()["ProductsPath"] ?? "products.json"));
builder.Services.AddSingleton<InventoryGate>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
// Without this, Development answers unreadable JSON with the stack trace instead of a simple ProblemDetails.
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);
// A missing "stock" must be a 400, not a silent 0.
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.RespectRequiredConstructorParameters = true);

var app = builder.Build();

// Gives a ProblemDetails body to the errors the framework returns empty, such as unreadable JSON.
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseSwaggerUI(options => options.SwaggerEndpoint("/openapi/v1.json", "Inventory API"));
}

app.MapGet("/products", async (InventoryGate gate, TimeProvider clock) =>
{
    DateOnly today = Today(clock);
    return await gate.RunAsync(async repository =>
        (await repository.GetAllAsync()).Select(product => ToResponse(product, today)).ToList());
});

app.MapGet("/products/{name}", async Task<Results<Ok<ProductResponse>, ProblemHttpResult>> (
    string name, InventoryGate gate, TimeProvider clock) =>
{
    DateOnly today = Today(clock);

    return await gate.RunAsync(async repository =>
    {
        Product? product = await repository.FindByNameAsync(name);

        return product == null
            ? ProductNotFound(name)
            : (Results<Ok<ProductResponse>, ProblemHttpResult>)TypedResults.Ok(ToResponse(product, today));
    });
})
.ProducesProblem(StatusCodes.Status404NotFound);

app.MapPost("/products", async Task<Results<Created<ProductResponse>, ProblemHttpResult>> (
    NewProductRequest request, InventoryGate gate, TimeProvider clock) =>
{
    Product product;

    try
    {
        product = request.ExpirationDate is DateOnly expiration
            ? new PerishableProduct(request.Name, request.Price, request.Stock, expiration)
            : new Product(request.Name, request.Price, request.Stock);
    }
    catch (ArgumentException ex)
    {
        return TypedResults.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
    }

    // A URL rule, not a business rule: these names do not fit in /products/{name}.
    if (product.Name.Contains('/') || product.Name is "." or "..")
    {
        return TypedResults.Problem("The name cannot contain \"/\" or be \".\" or \"..\".", statusCode: StatusCodes.Status400BadRequest);
    }

    return await gate.RunAsync(async repository =>
    {
        try
        {
            await repository.AddAsync(product);
        }
        catch (InvalidOperationException ex)
        {
            return TypedResults.Problem(ex.Message, statusCode: StatusCodes.Status409Conflict);
        }

        return (Results<Created<ProductResponse>, ProblemHttpResult>)
            TypedResults.Created($"/products/{Uri.EscapeDataString(product.Name)}", ToResponse(product, Today(clock)));
    });
})
.ProducesProblem(StatusCodes.Status400BadRequest)
.ProducesProblem(StatusCodes.Status409Conflict);

app.MapDelete("/products/{name}", async Task<Results<NoContent, ProblemHttpResult>> (
    string name, InventoryGate gate) =>
    await gate.RunAsync(async repository =>
        await repository.RemoveAsync(name) ? TypedResults.NoContent() : (Results<NoContent, ProblemHttpResult>)ProductNotFound(name)))
.ProducesProblem(StatusCodes.Status404NotFound);

app.MapPost("/products/{name}/sales", async Task<Results<Ok<SaleResponse>, ProblemHttpResult, ContentHttpResult>> (
    string name, QuantityRequest request, [FromHeader(Name = "Idempotency-Key")] string? key,
    HttpContext context, InventoryGate gate, TimeProvider clock) =>
{
    DateOnly today = Today(clock);

    return await gate.RunOnceAsync<Ok<SaleResponse>>(key, new("sale", name, request.Quantity), context, async repository =>
    {
        Product? product = await repository.FindByNameAsync(name);

        if (product == null)
        {
            return ProductNotFound(name);
        }

        try
        {
            product.Sell(request.Quantity, today);
        }
        catch (ArgumentException ex)
        {
            return TypedResults.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
        catch (InvalidOperationException ex)
        {
            return TypedResults.Problem(ex.Message, statusCode: StatusCodes.Status409Conflict);
        }

        await repository.UpdateAsync(product);
        decimal unitPrice = product.SalePrice(today);

        return TypedResults.Ok(new SaleResponse(request.Quantity, unitPrice, unitPrice * request.Quantity, product.Stock));
    });
})
.ProducesProblem(StatusCodes.Status400BadRequest)
.ProducesProblem(StatusCodes.Status404NotFound)
.ProducesProblem(StatusCodes.Status409Conflict)
.ProducesProblem(StatusCodes.Status422UnprocessableEntity);

app.MapPost("/products/{name}/restocks", async Task<Results<Ok<ProductResponse>, ProblemHttpResult, ContentHttpResult>> (
    string name, QuantityRequest request, [FromHeader(Name = "Idempotency-Key")] string? key,
    HttpContext context, InventoryGate gate, TimeProvider clock) =>
{
    DateOnly today = Today(clock);

    return await gate.RunOnceAsync<Ok<ProductResponse>>(key, new("restock", name, request.Quantity), context, async repository =>
    {
        Product? product = await repository.FindByNameAsync(name);

        if (product == null)
        {
            return ProductNotFound(name);
        }

        try
        {
            product.Restock(request.Quantity);
        }
        catch (ArgumentException ex)
        {
            return TypedResults.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }

        await repository.UpdateAsync(product);

        return TypedResults.Ok(ToResponse(product, today));
    });
})
.ProducesProblem(StatusCodes.Status400BadRequest)
.ProducesProblem(StatusCodes.Status404NotFound)
.ProducesProblem(StatusCodes.Status422UnprocessableEntity);

app.Run();

static ProblemHttpResult ProductNotFound(string name) =>
    TypedResults.Problem($"There is no product named \"{name}\".", statusCode: StatusCodes.Status404NotFound);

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
record NewProductRequest(string Name, decimal Price, int Stock, DateOnly? ExpirationDate = null);
record QuantityRequest(int Quantity);
record SaleResponse(int Quantity, decimal UnitPrice, decimal Total, int Stock);
