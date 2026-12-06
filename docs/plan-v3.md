# P3. Client-server: HTTP API

> Plan for P3 v1, put together from the /grill-me answers of 06/12/2026. Repo: https://github.com/SebaCuore/inventory-system (same system as P1 and P2). Next step: decomposition and solution map (I do them and review them with Claude).

## Problem and user
- **Problem:** the inventory only works inside one console process. Nobody else can use it at the same time, and the rules (sell, restock) run in whichever program holds the data.
- **User:** me (practice and portfolio).
- **Why it's needed:** it is the "course 3 API" announced in plan-v2: data persists (P2) and now requests arrive over the network and in parallel.

## What I want to learn
1. ASP.NET Core **Minimal APIs**: routes, parameters, DTOs, status codes and ProblemDetails.
2. Calling an API from a client with `HttpClient` and JSON.
3. Concurrency on a server: why a singleton repository needs a `SemaphoreSlim` when requests run in parallel.
4. OpenAPI and Swagger UI: how the API describes itself and how to try it from the browser.
5. Idempotency: an `Idempotency-Key` that makes a retried sale safe.
6. Integration tests with `WebApplicationFactory`.
7. **Working with an agent:** have Claude Code write the code and the tests, while I can understand what it touched, review the diff and decide whether it is right.

## v1 scope
### Includes
1. A new project `src/Inventory.Api` (Minimal APIs) that references `Inventory.Core` and uses `JsonProductRepository`.
2. Six endpoints, one per menu option:
   - `GET /products`: all products, with today's price and status
   - `GET /products/{name}`: one product
   - `POST /products`: add a product (regular or perishable)
   - `DELETE /products/{name}`: remove a product
   - `POST /products/{name}/sales` `{ quantity }`: register a sale
   - `POST /products/{name}/restocks` `{ quantity }`: register a restock
3. Sell and restock run **on the server** (`Product.Sell` / `Product.Restock`). There is no `PUT` that sends the new stock, because that would bring back the lost update fixed in #27, now between clients.
4. **Thread safety (core):** the repository is registered as a singleton, with a `SemaphoreSlim` around each operation (the idea behind #28, which was closed as not planned).
5. Errors as simple **ProblemDetails**: `400` invalid input, `404` product not found, `409` name already exists / not enough stock / product expired.
6. The data on the wire is small **DTO records** defined in the Api project. `Inventory.ConsoleApp` keeps its menu and `ConsoleInput`, calls the API with `HttpClient`, declares its own copy of the DTOs and **no longer references Core**. The server URL is one constant (`http://localhost:5xxx`).
7. **Client timeout (core):** `HttpClient.Timeout` is set, so the console shows an error instead of waiting forever when the API does not answer. No retries here; they belong to idempotency (item 10).
8. **Swagger:** `AddOpenApi()` / `MapOpenApi()` (built in) for the document at `/openapi/v1.json`, plus `Swashbuckle.AspNetCore.SwaggerUI` for the page at `/swagger`. Development environment only.
9. Integration tests with `WebApplicationFactory` in `tests/Inventory.Tests`, using a temporary JSON file. They include 100 parallel `POST /sales`.
10. **Idempotency and retries (extra, last):**
    - Optional `Idempotency-Key` header, only on sales and restocks. Without it, the request works as before.
    - Used keys are kept in memory, under the same `SemaphoreSlim` as the operation, so "check the key + sell" is one step (`shortcut:` keys are lost on restart).
    - A repeated key gets an exact replay of the first status and body, including errors.
    - The same key with a different product or quantity gets `422`.
    - The console creates a new `Guid` per sale or restock and retries once with the same key on a network error or timeout.
    - Test: the same sale sent twice with the same key → the stock drops only once.

### Does not include (for later)
- Authentication, HTTPS setup, Docker, deployment.
- Database (the data stays in `products.json`).
- Web UI.
- A configurable server URL in the client.
- Persisting idempotency keys, and making them expire.
- Tests for the console client.

## Design decisions to resolve (in the decomposition)
1. **Success status codes:** `201` vs `200` on `POST /products`, `204` vs `200` on `DELETE`, and what sales and restocks return (the updated product, or only the sale total).
2. **Whose "today":** prices and expiry use the server's date. How to make that testable (an injected clock, or the date passed in).
3. **Mapping exceptions:** how to turn Core's `ArgumentException` / `InvalidOperationException` into `400` / `409` without parsing messages (for example, "not found" vs "not enough stock" vs "expired").
4. **Test storage:** how the tests give the API a temporary JSON path (configuration, or replacing the singleton in `WebApplicationFactory`).
5. **Where the semaphore lives:** inside `JsonProductRepository`, or in a small server-side service that wraps "find + sell + save" (and later the idempotency check) as one step.
6. **Timeout value:** how many seconds `HttpClient.Timeout` waits, and what the console shows when it expires (the sale may or may not have happened on the server).

## SMART goal
Have P3 v1 with the 6 endpoints, thread safety, the console as client and Swagger working (idempotency if time allows), with the tests passing and each task with its issue and its PR. I must understand and be able to explain every change the agent made. Deadline 23/12/2026, aiming to finish earlier.

## v3 is done when...
- [ ] With the API running, the console can add, list, sell, restock and remove products through HTTP.
- [ ] If the API is stopped or does not answer, the console shows an error after the timeout instead of hanging.
- [ ] `/swagger` shows the 6 endpoints in Development, and they can be tried with "Try it out".
- [ ] A test with 100 parallel `POST /sales` of 1 unit on a product with stock 50 always ends with 50 accepted, 50 rejected and stock 0, and `products.json` is valid and matches that stock.
- [ ] Errors come back as ProblemDetails with `400` / `404` / `409`.
- [ ] (extra) The same sale sent twice with the same `Idempotency-Key` lowers the stock only once, and both responses are equal.
- [ ] `dotnet test` passes with no errors.
- [ ] Each task had its issue, its branch and its PR, reviewed by me before the merge.
- [ ] I pass the final exam: explain the agent's changes and find bugs in API, concurrency and idempotency code.

## Schedule (deadline: 23/12, aiming earlier)
Pace: 1 hour per day, about 7 hours per week. If time runs short, scope is cut (first idempotency, which is extra); the date does not move.

| Week | Milestone |
| ---- | --------- |
| 1 (7/12 to 13/12) | Decomposition and map reviewed; Api project with the 6 endpoints, ProblemDetails and Swagger; first `WebApplicationFactory` tests |
| 2 (14/12 to 20/12) | Thread safety with the 100 parallel sales test; console as `HttpClient` client |
| 3 (21/12 to 23/12) | Idempotency (extra); exam |

## Way of working with the agent
1. For each issue: a prompt with clear constraints (what to change, what not to touch, how to verify).
2. The agent writes the code and the tests; it explains with `/explain-code` when I ask.
3. I review: `git diff`, I run `dotnet test`, the API (and `/swagger`) and the console, and I use `/ponytail-review` before the PR.
4. If I don't understand something, it is not merged until I do.

## Resources
- **Known technologies:** C#, .NET 10, xUnit, Git, lazygit, Claude Code, `System.Text.Json`, `async`/`await`, `lock`.
- **New technologies:** ASP.NET Core Minimal APIs, `HttpClient`, ProblemDetails, `Microsoft.AspNetCore.OpenApi`, `Swashbuckle.AspNetCore.SwaggerUI`, `Microsoft.AspNetCore.Mvc.Testing` (`WebApplicationFactory`), `SemaphoreSlim`, idempotency keys.
- **Costs:** none (Claude Pro).

## Risks (and how to test them first)
- **The JSON repository is not thread-safe** (comment at the top of `JsonProductRepository`, #28 closed). Test first: the 100 parallel sales test over HTTP, before the semaphore, to see it fail.
- **Two requests with the same key at the same time** sell twice if the key check and the sale are not in the same protected step. Test: send the same key in parallel, not only one after the other.
- **Mapping exceptions to status codes** can get fragile if it depends on message text (design decision 3).
- **Not understanding how Swagger is wired.** Ask for `/explain-code` on the `Program.cs` of the API before merging.

## For later
- Authentication and HTTPS.
- Docker and deployment.
- Database instead of JSON.
- Persisting idempotency keys and making them expire.
- Atomic file writing (from plan-v2).
- `ReadDecimal` with fixed culture (from plan-v2).
- `dotnet format --verify-no-changes` in CI (from plan-v2).
