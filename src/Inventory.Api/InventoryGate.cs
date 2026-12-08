using Inventory.Core;

// One request at a time touches the repository: find + change + save is a single step.
// The idempotency-key check (#42) belongs inside the same step.
public sealed class InventoryGate(IProductRepository repository)
{
    private readonly SemaphoreSlim gate = new(1, 1);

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
}
