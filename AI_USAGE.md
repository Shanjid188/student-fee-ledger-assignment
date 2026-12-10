# AI Usage

Claude Code (Anthropic) is used as a pair-programming assistant on this project. The author gives the direction and approves the architecture; the assistant drafts documents and code and runs the build/tests.

## What AI produced
- **Planning:** all documents in `docs/` and `DECISIONS.md` (requirements analysis, schema, API contract, architecture, test plan, resolution of the open questions).
- **Phase 1 backend:** solution structure, domain entities, discount/receipt/business-day logic, EF Core configuration and migrations (including the hand-written SQL for append-only triggers and the balances view), Redis cache store, exception middleware, health endpoints, Dockerfile/compose, and the unit + integration tests.
- **Phase 2/3:** API services and controllers, the whole React frontend, the Node load test, README updates.

## Mistakes the AI made and how they were caught
- The first version of the payment form omitted the `method` field the API requires. Exercising the real API with curl (not just type-checking) returned 422, so a method selector was added.
- API field errors were shown twice in the UI message (detail + field text). Found when reading the real 422 body; fixed in the API client.
- `npm create vite` is interactive and was cancelled; the project files were written by hand and verified with `tsc`, `vite build` and `vitest`.
- Browser automation was unavailable in this session, so the UI was verified through type-checking, build and the same API calls the screens make, not by clicking through it. A manual click-through is still recommended.

## How it was verified (not taken on trust)
- `dotnet build`, `dotnet test` (61 unit + 36 integration tests, executed against a real PostgreSQL container).
- Migrations applied to a real database, rolled back to empty and re-applied; EF reported no model drift.
- The Docker image was built and the container exercised on `http://localhost:8080`.
- Failures found along the way and fixed by investigation, e.g. a wrong SQLSTATE expectation in a test (CHECK fires before UNIQUE), connection-pool exhaustion in a concurrency test, and a TestServer/runtime-version incompatibility on a machine that only has the .NET 10 runtime.

## Where human judgement is required
- Open design questions (receipt layout, discount allocation, status-code convention, etc.) were delegated to the assistant under the rule "mandatory assignment text wins; never weaken receipt integrity, concurrency safety or immutability". Each decision and the ones that can affect financial correctness are listed in `DECISIONS.md` §3a for the author to re-check.

This file is updated at the end of each phase.
