# inventory-system

## Project
- .NET 10 solution: src/Inventory.Core (rules), src/Inventory.ConsoleApp (console), tests/Inventory.Tests (xUnit).
- Verify with `dotnet build` and `dotnet test`.
- Everything in Git and GitHub is in English.

## Rules for the agent
- Before coding, state your assumptions. If something is unclear, or the issue could be read in more than one way, ask before deciding.
- If you choose a different approach than the one in the issue, the plan or the spike, say so and explain why before implementing it.
- Touch only what the task needs. Do not refactor or "improve" unrelated code; mention it at the end instead.

## Explanations
- When you explain something or report on finished work, write it first in English (B2 level), then the full version in Spanish.
- Write them as two separate blocks, with an "English" heading and a "Español" heading. Never mix both languages sentence by sentence.
- Keep code, commands and technical terms in English in both versions.

## Plans and reports
Before implementing an issue, present the plan in this order:
1. What I will do (one or two sentences).
2. Why: the problem it solves.
3. Files I will touch and what changes in each.
4. New concepts, two sentences each.
5. How I will verify it.

After implementing, report in this order:
1. What I did.
2. Why this way, and which alternative I discarded.
3. Order to read the diff: tests, then Core, then the console.
4. What could go wrong, or what I left out on purpose.

## Planning
- Before planning new work, explain the current state of the repo: what is done, and what the new work reuses or changes.
- Leave design decisions as open questions for me; do not decide them yourself.
- Plans live in docs/plan-vN.md, with the same sections as the previous plan.
- Issues: order them by priority (the minimum end-to-end path first), mark each as core or extra, and show me the list before creating anything.
- When a /grill-me session ends, write the plan to docs/plan-vN.md.

## Agent skills

### Issue tracker

Issues live in GitHub Issues (`gh` CLI). See `docs/agents/issue-tracker.md`.

### Triage labels

Default five-label vocabulary (`needs-triage`, `needs-info`, `ready-for-agent`, `ready-for-human`, `wontfix`). See `docs/agents/triage-labels.md`.

### Domain docs

Single-context: one `GLOSSARY.md` + `docs/adr/` at the repo root. See `docs/agents/domain.md`.