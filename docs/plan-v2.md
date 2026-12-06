# P2. JSON persistence and concurrency

> Plan for P2 v1, put together from the answers of 03/12/2026. Repo: https://github.com/SebaCuore/inventory-system (same system as P1). Next step: decomposition and solution map (I do them and review them with Claude).

## Problem and user
- **Problem:** the inventory loses all its data when it closes, and nobody ever tested what happens if several sales arrive at the same time.
- **User:** me (practice and portfolio).
- **Why it's needed:** it is the step before the course 3 API, where data has to persist and requests arrive in parallel.

## What I want to learn
1. `async` and `await` applied to reading and writing files.
2. JSON serialization with `System.Text.Json`.
3. Concurrency: what a race condition is and how to avoid it.
4. **Working with an agent:** have Claude Code write the code and the tests, while I can understand what it touched, review the diff and decide whether it is right.

## v1 scope
### Includes
1. A repository that saves and loads products in a JSON file, with the same interface as the in-memory one.
2. When the program opens, the saved products are loaded.
3. It saves **after every change** (add, sell, restock, delete).
4. A simulation of several simultaneous sales of the same product that shows the race condition.
5. The protection that prevents it: stock never goes negative.
6. Tests for the JSON repository and for concurrency.

### Does not include (for later)
- Reading decimals according to regional settings (`ReadDecimal`): it stays as it is.
- Atomic file writing (write to a temporary file and replace), so that a crash during saving does not leave the JSON corrupted.
- Database, API, graphical interface.

## Design decisions to resolve (in the decomposition)
1. **The interface and `async`:** if the repository methods change to return `Task`, the in-memory one, the console and the tests change too.
2. **Saving the product type:** in the JSON, a perishable has to be marked as such so it can be rebuilt as `PerishableProduct` on load.
3. **Rebuilding objects:** the serializer has to be able to create a `Product` using its constructor, because the properties have no public `set`.
4. **Simultaneous saves:** if several parallel sales save the file at the same time, the write also needs protection.

## SMART goal
Have P2 v1 with the 6 features, the tests passing and each task with its issue and its PR, understanding and being able to explain every change the agent made, in 2 weeks (until 17/12/2026).

## v2 is done when...
- [x] After closing and reopening the program, the products and their stock are the same.
- [x] A simulation of 100 parallel sales of 1 unit on a product with stock 50 always ends with 50 accepted sales, 50 rejected and stock 0, never negative, repeated several times.
- [x] `dotnet test` passes with no errors.
- [x] Each task had its issue, its branch and its PR, reviewed by me before the merge.
- [x] I pass the final exam: explain the agent's changes and find bugs in persistence and concurrency code.

## Schedule (deadline: 17/12)
Pace: 1 hour per day, about 7 hours per week. If time runs short, scope is cut (first the console simulation; the concurrency test stays), the date does not move.

| Week | Milestone |
| ---- | --------- |
| 1 (4/12 to 10/12) | Decomposition and map reviewed; small JSON test with a perishable; JSON repository with its tests |
| 2 (11/12 to 17/12) | Console using the JSON repository; simulation and concurrency protection; exam |

## Way of working with the agent
1. For each issue: a prompt with clear constraints (what to change, what not to touch, how to verify).
2. The agent writes the code and the tests; it explains with `/explain-code` when I ask.
3. I review: `git diff`, I run `dotnet test` and the program, I use `/ponytail-review` before the PR.
4. If I don't understand something, it is not merged until I do.

## Resources
- **Known technologies:** C#, .NET 10, xUnit, Git, lazygit, Claude Code.
- **New technologies:** `System.Text.Json`, `async`/`await` with files, `lock` or `SemaphoreSlim`.
- **Costs:** none (Claude Pro).

## Risks (and how to test them first)
- **Serializing a perishable and rebuilding it** (decisions 2 and 3). Small test: a throwaway console program that saves a list with a regular product and a perishable, reads it back and shows the types.
- **Not understanding the agent's asynchronous code.** Ask it for `/explain-code` on the "sell and save" path before merging.

## For later
- Atomic file writing.
- `ReadDecimal` with fixed culture.
- `dotnet format --verify-no-changes` in CI.
