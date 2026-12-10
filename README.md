# Student Fee & Due Ledger

Take-home assignment: a fee and due ledger for a multi-branch IT training institute.

**Stack:** .NET 8 / C# · EF Core · PostgreSQL 16 · Redis 7 · React 18 + TypeScript (Vite)

## Status

| Phase | State |
|---|---|
| Planning docs (`docs/`, `DECISIONS.md`) | done |
| Phase 1 – backend foundation | done |
| **Phase 2 – catalog, admission, payments, reversals, reports (API)** | **done**: all endpoints below, verified by real-PostgreSQL integration tests |
| **Phase 3 – frontend (React)** | **done**: Setup, Admission, Students, Student details (payments/reversals), Daily collection, Branch dues |
| Bonus | **done**: branch due report (API + UI) and a load/integrity test with measured results below |

## API (implemented; details in `docs/API_DESIGN.md`, live docs at `/swagger`)

| Method & path | Purpose |
|---|---|
| `POST /branches`, `GET /branches` | create (unique case-insensitive name, auto code 001–999) / list |
| `POST /programs`, `GET /programs` | create program with courses / list with current fees |
| `PATCH /courses/{id}` | change a course's **current** fee (existing students keep their snapshot) |
| `POST /students/preview`, `POST /students` | admission preview / admit (snapshot of fees + discount; `Idempotency-Key` header) |
| `GET /students?search=&page=&pageSize=`, `GET /students/{id}` | search by name or mobile / full details with payments, reversals, per-course breakdown |
| `POST /students/{id}/payments` | take a payment at any branch (`Idempotency-Key` header); 422 if it exceeds the due or `receivedAt` is in the future |
| `POST /payments/{id}/reversal` | reverse with mandatory reason; 409 if already reversed |
| `GET /branches/{id}/collections?date=YYYY-MM-DD` | daily collection (Asia/Dhaka day) |
| `GET /branches/{id}/due-report` | bonus: payable/paid/due per program |

Timestamps are UTC and serialised as `...+00:00` (equivalent to `Z`). Money is whole BDT integers.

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

No credentials are committed. `Cors__AllowedOrigins` (optional, `;`-separated) restricts browser origins; by default any origin is allowed because the app has no login or cookies.

### Without Docker for the app

```bash
docker compose up -d postgres redis      # dependencies only
cd backend
export ConnectionStrings__Postgres="Host=localhost;Port=5432;Database=feeledger;Username=feeledger;Password=<your .env password>"
export ConnectionStrings__Redis="localhost:6379"
dotnet run --project src/FeeLedger.Api   # http://localhost:8080
```
(Use the host ports from your `.env`; `POSTGRES_PORT`/`REDIS_PORT` default to 5432/6379.)

## Run the frontend

Prerequisites: Node 18+ and the backend running on `http://localhost:8080` (see above).

```bash
cd frontend
cp .env.example .env.development     # VITE_API_BASE_URL=http://localhost:8080 (change if the backend is elsewhere)
npm install
npm run dev                          # http://localhost:5173
```
Production build: `npm run build` (output in `frontend/dist`, serve with any static host; the backend URL is baked in at build time from `VITE_API_BASE_URL`). If the variable is unset it defaults to `http://localhost:8080`.

First use: open **Setup**, create a branch and a program with courses, pick your branch in the top-right menu, then use **Admission** and **Students**.

## Tests

```bash
cd backend
dotnet test          # Docker must be running: integration tests start a real PostgreSQL via Testcontainers
```

Results of the last run on the development machine (2026-12-10, real execution):

| Project | Result |
|---|---|
| `FeeLedger.Core.Tests` (net8.0) | **61 passed, 0 failed** – discount rounding/allocation (incl. 20,000-case invariant property test), receipt format, Asia/Dhaka windows |
| `FeeLedger.Integration.Tests` (net10.0*) | **97 passed, 0 failed** – API flows plus migrations on a fresh PostgreSQL, gapless/unique receipts (100 concurrent inserts), rollback consumes no number, append-only triggers, one-reversal-per-payment, snapshot-total and fee-immutability constraints, health/error-mapping |

\* The integration tests target net10.0 when the SDK is ≥ 10 and net8.0 otherwise (see DECISIONS §7). The application itself is net8.0; the Docker image was built and run on the official .NET 8 images.

Also verified by hand: `docker compose up` + a curl admission/payment/overpayment/report flow (receipt `0010000001`, due 30275, 422 on overpay, report key present in real Redis); `docker compose up` → app answers on `http://localhost:8080` (`/health` 200, `/health/ready` reports postgres + redis up); EF migrations apply, roll back to empty (`database update 0`) and re-apply; no pending model changes.

Frontend: `cd frontend && npm test` (date/timezone helpers) and `npm run typecheck`.

### Load test (bonus)

`load/loadtest.mjs` (Node 18+, no dependencies) creates its own branch/program/students, then (1) fires 900 payments for 300 students with 100 in flight, (2) has 60 cashiers pay the same student at once, and (3) audits that the branch's receipt numbers are exactly 1..N, that the due never went negative and that the report agrees.

```bash
node load/loadtest.mjs http://localhost:8080 300 100
```
Measured result (2026-12-10, Windows laptop, everything in Docker Desktop, one app instance):

| Check | Result |
|---|---|
| 900 payments, 100 concurrent | 900 × 201, 0 errors, **197 req/s**, p50 323 ms, p95 1549 ms, p99 2318 ms |
| 60 cashiers × ৳100 on one student (payable 2,700) | exactly **27 accepted, 33 rejected (422)**, final due 0 |
| Receipt audit (927 receipts) | sequence 1..927, **gapless and unique**, branch prefix correct |

Latency is dominated by the per-branch receipt counter row lock (that serialisation is what guarantees gapless numbers) and a laptop running everything in containers; numbers on real hardware will differ. This is a single-instance run; multi-instance runs were not measured.

## Repository layout

```
backend/    FeeLedger.sln · src/{FeeLedger.Core, FeeLedger.Infrastructure, FeeLedger.Api} · tests/ · Dockerfile
frontend/   Vite + React 18 + TypeScript app · load/ load test
docs/       REQUIREMENTS · DATABASE_DESIGN · API_DESIGN · TECHNICAL_ARCHITECTURE · TEST_PLAN
DECISIONS.md   assumptions, resolved questions, trade-offs, production notes
AI_USAGE.md    how AI assistance was used
```

## Documents
[Requirements](docs/REQUIREMENTS.md) · [Database design](docs/DATABASE_DESIGN.md) · [API design](docs/API_DESIGN.md) · [Technical architecture](docs/TECHNICAL_ARCHITECTURE.md) · [Test plan](docs/TEST_PLAN.md) · [Decisions](DECISIONS.md)
