# Student Fee & Due Ledger

Take-home assignment: a fee and due ledger for a multi-branch IT training institute.

**Stack:** .NET 8 / C# · EF Core · PostgreSQL 16 · Redis 7 · React 18 + TypeScript (frontend: not started)

## Status

| Phase | State |
|---|---|
| Planning docs (`docs/`, `DECISIONS.md`) | done |
| **Phase 1 – backend foundation** | **done** (this commit): domain, DB schema/migrations, DI, error handling, health, Swagger, Dockerfile, tests |
| Phase 2 – catalog, admission, payments, reversals, reports (API) | not started |
| Phase 3 – frontend | not started |
| Bonus – branch due report, k6 load test | not started (no load-test results exist yet) |

The business endpoints (`/branches`, `/students`, `/payments/...`) are **not implemented yet**; only `/health`, `/health/ready` and `/swagger` exist.

## Run it

Prerequisites: Docker (Compose v2). For development/tests also the .NET SDK 8+ (10 works).

```bash
cp .env.example .env            # then set POSTGRES_PASSWORD (git-ignored file)
docker compose up -d --build    # postgres + redis + app
curl http://localhost:8080/health/ready
# Swagger UI: http://localhost:8080/swagger
```

Migrations are applied automatically at startup (under a PostgreSQL advisory lock, so several instances can start together). Disable with `Database__AutoMigrate=false`.

### Configuration (environment variables)

| Variable | Meaning | Example |
|---|---|---|
| `ConnectionStrings__Postgres` | PostgreSQL connection string (**required**) | `Host=localhost;Port=5432;Database=feeledger;Username=feeledger;Password=...` |
| `ConnectionStrings__Redis` | Redis connection string (**required**; Redis is only a cache) | `localhost:6379` |
| `ASPNETCORE_URLS` | listen address (default `http://+:8080`) | `http://+:8080` |
| `Database__AutoMigrate` | apply migrations on startup (default `true`) | `false` |
| `POSTGRES_PASSWORD`, `POSTGRES_PORT`, `REDIS_PORT` | used by `docker-compose.yml` via `.env` | see `.env.example` |

No credentials are committed. The frontend's backend-URL variable (`VITE_API_BASE_URL`) arrives with the frontend phase.

### Without Docker for the app

```bash
docker compose up -d postgres redis      # dependencies only
cd backend
export ConnectionStrings__Postgres="Host=localhost;Port=5432;Database=feeledger;Username=feeledger;Password=<your .env password>"
export ConnectionStrings__Redis="localhost:6379"
dotnet run --project src/FeeLedger.Api   # http://localhost:8080
```
(Use the host ports from your `.env`; `POSTGRES_PORT`/`REDIS_PORT` default to 5432/6379.)

## Tests

```bash
cd backend
dotnet test          # Docker must be running: integration tests start a real PostgreSQL via Testcontainers
```

Results of the last run on the development machine (2026-12-10, real execution):

| Project | Result |
|---|---|
| `FeeLedger.Core.Tests` (net8.0) | **61 passed, 0 failed** – discount rounding/allocation (incl. 20,000-case invariant property test), receipt format, Asia/Dhaka windows |
| `FeeLedger.Integration.Tests` (net10.0*) | **36 passed, 0 failed** – migrations on a fresh PostgreSQL, gapless/unique receipts (100 concurrent inserts), rollback consumes no number, append-only triggers, one-reversal-per-payment, snapshot-total and fee-immutability constraints, health/error-mapping |

\* The integration tests target net10.0 when the SDK is ≥ 10 and net8.0 otherwise (see DECISIONS §7). The application itself is net8.0; the Docker image was built and run on the official .NET 8 images.

Also verified by hand: `docker compose up` → app answers on `http://localhost:8080` (`/health` 200, `/health/ready` reports postgres + redis up); EF migrations apply, roll back to empty (`database update 0`) and re-apply; no pending model changes.

## Repository layout

```
backend/    FeeLedger.sln · src/{FeeLedger.Core, FeeLedger.Infrastructure, FeeLedger.Api} · tests/ · Dockerfile
frontend/   (React app – not started)
docs/       REQUIREMENTS · DATABASE_DESIGN · API_DESIGN · TECHNICAL_ARCHITECTURE · TEST_PLAN
DECISIONS.md   assumptions, resolved questions, trade-offs, production notes
AI_USAGE.md    how AI assistance was used
```

## Documents
[Requirements](docs/REQUIREMENTS.md) · [Database design](docs/DATABASE_DESIGN.md) · [API design](docs/API_DESIGN.md) · [Technical architecture](docs/TECHNICAL_ARCHITECTURE.md) · [Test plan](docs/TEST_PLAN.md) · [Decisions](DECISIONS.md)
