using System.Text;
using Inventory.Core;
using Microsoft.AspNetCore.Http.HttpResults;

// What a key was used for: a repeat must match all of it.
public record KeyedRequest(string Operation, string Name, int Quantity);

// One request at a time touches the repository: find + change + save is a single step.
// The idempotency-key check is inside the same step.
public sealed class InventoryGate(IProductRepository repository)
{
    private readonly SemaphoreSlim gate = new(1, 1);
    // shortcut: keys are lost on restart and never expire; persist them with an expiry when the data moves to a database.
    private readonly Dictionary<string, (KeyedRequest Request, ContentHttpResult Response)> usedKeys = new();

    // Like RunAsync, but the step runs only once per key; a repeated key gets the first response again.
    public Task<Results<TOk, ProblemHttpResult, ContentHttpResult>> RunOnceAsync<TOk>(
        string? key,
        KeyedRequest request,
        HttpContext context,
        Func<IProductRepository, Task<Results<TOk, ProblemHttpResult, ContentHttpResult>>> step)
        where TOk : IResult =>
        RunAsync<Results<TOk, ProblemHttpResult, ContentHttpResult>>(async repository =>
        {
            if (string.IsNullOrEmpty(key))
            {
                return await step(repository);
            }

            // Product names ignore case, so the same request can arrive written differently.
            request = request with { Name = request.Name.ToUpperInvariant() };

            if (!usedKeys.TryGetValue(key, out var used))
            {
                usedKeys[key] = used = (request, await RenderAsync(await step(repository), context));
            }

            return used.Request == request
                ? used.Response
                : TypedResults.Problem(
                    "This Idempotency-Key was already used for a different request.",
                    statusCode: StatusCodes.Status422UnprocessableEntity);
        });

    public async Task<T> RunAsync<T>(Func<IProductRepository, Task<T>> step)
    {
        await gate.WaitAsync();

        try
        {
            return await step(repository);
        }
        finally
        {
            gate.Release();
        }
    }

    // Keeps the response as text: running the same result again would put a new traceId in an error.
    private static async Task<ContentHttpResult> RenderAsync(IResult result, HttpContext context)
    {
        var rendered = new DefaultHttpContext { RequestServices = context.RequestServices };
        using var body = new MemoryStream();
        rendered.Response.Body = body;

        await result.ExecuteAsync(rendered);

        return TypedResults.Text(
            Encoding.UTF8.GetString(body.ToArray()), rendered.Response.ContentType, statusCode: rendered.Response.StatusCode);
    }
}
