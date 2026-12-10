# TECHNICAL ARCHITECTURE

## 1. Overview
One deployable backend (ASP.NET Core 8, modular monolith — no microservices) + PostgreSQL 16 (system of record) + Redis 7 (cache only) + React 18/TS SPA served by the same Kestrel process on **:8080**.

```mermaid
flowchart LR
  B[Browser SPA<br/>React 18 + TS] -->|HTTP JSON same origin| A1[App instance 1<br/>:8080]
  B --> A2[App instance N]
  A1 & A2 -->|txns, row locks, constraints| PG[(PostgreSQL<br/>source of truth)]
  A1 & A2 -.->|cache-aside, fail-open| R[(Redis<br/>cache only)]
```
Stateless instances; every correctness guarantee lives in PostgreSQL. Redis outage = slower, never wrong.

## 2. Backend

### 2.1 Solution layout (`backend/`)
```
backend/
  FeeLedger.sln
  src/
    FeeLedger.Api/            # Program.cs, controllers/endpoints, DTOs, validators, ProblemDetails middleware,
                              # static-file hosting of SPA (wwwroot), health checks, config binding
    FeeLedger.Core/           # PURE logic, no I/O: Money rules, DiscountCalculator, ReceiptNumber,
                              # BusinessClock/Dhaka day windows, domain errors, service interfaces (IClock, ICache)
    FeeLedger.Infrastructure/ # EF Core DbContext+migrations, SQL for locks/counters, services that own transactions
                              # (AdmissionService, PaymentService, ReversalService, ReportService, CatalogService),
                              # Redis cache, SystemClock
  tests/
    FeeLedger.Core.Tests/            # xUnit unit tests (pure)
    FeeLedger.Integration.Tests/     # xUnit + Testcontainers(Postgres,Redis) + WebApplicationFactory
  load/  k6 script
```
### 2.2 Responsibilities
| Component | Responsibility |
|---|---|
| Controllers | HTTP mapping only: bind, validate shape, call one service, map result/exception → status |
| Validators (FluentValidation or hand-rolled) | field rules → 422 with field errors |
| `DiscountCalculator` (Core) | integer-only half-up total discount + largest-remainder allocation |
| `ReceiptNumber` (Core) | `Format(code, seq)` / `Parse`; capacity constants |
| `BusinessDay` (Core) | Dhaka date ⇄ UTC window |
| `PaymentService` | **the** payment transaction (§5–6) |
| `ReversalService` | reversal transaction (§7) |
| `AdmissionService` | admission transaction + preview |
| `CatalogService` | branches/programs/courses CRUD, fee patch, branch-code allocation |
| `ReportService` | daily collection, branch due |
| `ICacheStore` | Redis get/set/remove with JSON, swallow+log failures |
**No generic repository layer**: EF Core's `DbContext` is already unit-of-work/repository; the hot paths need hand-written SQL (`FOR NO KEY UPDATE`, `UPDATE … RETURNING`) anyway. Services use `DbContext` + `Database.SqlQuery`. Trade-off logged D-05.

ORM: **EF Core 8 + Npgsql** (migrations, change tracking for simple CRUD) with raw SQL for locking statements. Alternative Dapper rejected only to save time on migrations/mapping.

### 2.3 Cross-cutting
- `IClock` (`UtcNow`) injected everywhere → deterministic tests.
- Global exception middleware: domain exceptions → ProblemDetails with codes; Npgsql `23505/23514/40001/40P01/55P03` mapped explicitly; unknown → 500 generic + `traceId`.
- Structured logging (Serilog console JSON), request logging with traceId.
- Config only via env: `ConnectionStrings__Postgres`, `ConnectionStrings__Redis`, `ASPNETCORE_URLS`.

## 3. Frontend (`frontend/`)
Vite + React 18 + TypeScript (strict). Libraries: `react-router-dom` (**HashRouter**, so every non-hash path on :8080 belongs to the API), `@tanstack/react-query` (fetching/caching/invalidation, in-flight state), `react-hook-form` + `zod` (forms), small CSS (Tailwind or plain CSS modules). No mock data layer.
```
frontend/src/
  api/        client.ts (fetch wrapper, base URL from VITE_API_BASE_URL, ApiError parsing), endpoints.ts, types.ts
  state/      BranchContext (selected branch persisted in localStorage)
  lib/        datetime.ts (Asia/Dhaka formatting, todayInDhaka, dhakaLocal→UTC), money.ts (৳ formatting), errors.ts
  components/ TopBar(BranchSelect), ErrorBoundary, ErrorBanner, Toast, ConfirmDialog, Spinner, EmptyState, DataTable
  pages/      Setup/(Branches, Programs, CourseFees), Admission, Students, StudentDetails, DailyCollection, BranchDue
```
### 3.1 Screens → endpoints
Setup (branch, program+courses, fee edit) · Admission (`POST /students/preview` live, `POST /students`) · Students (`GET /students?search`) · Details (`GET /students/{id}`, payment form, reverse dialog) · Daily Collection (`GET …/collections`) · Branch Due (bonus).
### 3.2 Money & time in UI
Integers only (`Number.isInteger` + `inputMode="numeric"`); display `৳ 12,345` via `Intl.NumberFormat('en-BD')`. All timestamps via `Intl.DateTimeFormat('en-GB',{timeZone:'Asia/Dhaka', …})` and labelled "BST (Dhaka)". Date pickers' "today" = Dhaka today, not browser local.
### 3.3 Double-click protection (UI half of NFR-06)
Submit buttons disabled while mutation in flight; payment form generates an `Idempotency-Key` (uuid) on mount, reused for retries of the *same* attempt, regenerated after success. Reverse uses a confirm dialog + disabled button while pending; `409 ALREADY_REVERSED` is shown as info and the page refreshes.
### 3.4 Error handling (NFR-09)
`ErrorBoundary` around routes (friendly fallback, "Reload" button); API client converts every failure — including network down/timeouts/non-JSON — into `ApiError{code,message}`; mapped to inline field errors (422 `errors[]`) or a visible banner/toast; per-screen loading skeletons and empty states. Never blank, never console-only.

## 4. Money & discount
- Type: `long` in C#, `bigint` in PG. No `double/float/decimal` for amounts. Percent parsed as `decimal`, validated ≤2 dp, converted to integer **basis points** `bp = percent×100` (0…10000).
- **Total discount (FR-61):** `D = floor((T × bp + 5000) / 10000)` — integer arithmetic; "+5000" is +0.5 so exact .5 goes up. Check: T=875, 10% → bp=1000 → (875000+5000)/10000 = 88 ✓ (87.5→88). Overflow: T ≤ 50 courses×10⁷ = 5×10⁸; ×10⁴ = 5×10¹² ≪ 9.2×10¹⁸.
- **Course allocation (largest remainder; deterministic):**
  1. `num_i = fee_i × D`; `base_i = floor(num_i / T)`; `rem_i = num_i mod T`.
  2. `R = D − Σ base_i` (0 ≤ R < n).
  3. Sort courses by `rem_i` desc, tie-break `courseId` asc; give +1 to the first R.
  4. `payable_i = fee_i − discount_i`.
  Properties: Σ discount_i = D exactly; Σ payable_i = T − D; 0 ≤ discount_i ≤ fee_i (since `fee_i·D/T < fee_i` when D<T, and exact when D=T); identical input ⇒ identical output on every instance; the extra taka goes where the true fractional share is largest (fairest).
  Worked example: fees 100/100/100, 10.5% → D=32 (31.5↑). base=10 each, R=2, all rem equal(200) → ids asc get +1 → discounts 11/11/10, payables 89/89/90, Σ=268 ✓.
  Alternative rejected: independently rounding each course (sum may differ from D); "dump remainder on last course" (arbitrary, can skew).
- `due = totalPayable − Σ(non-reversed payments)`, computed from the ledger.

## 5. Receipt numbering (gapless, per branch, no SEQUENCE)

**Format (decision D-02):** `BBB` + `SSSSSSS` = 3-digit branch code + 7-digit zero-padded per-branch sequence, e.g. `0010000007`. Capacity: 999 branches × 9,999,999 receipts per branch (at 500/min, ≈ 13.9 years/branch). Branch code is allocated once at branch creation from `branch_code_allocator` (`UPDATE … SET last_code=last_code+1 RETURNING last_code` — row-locked, CHECK ≤999). Code `000` never used. Receipt numbers are strings (`char(10)`) — leading zeros preserved everywhere (API/JSON/UI).

**Algorithm (inside the payment transaction, §6):**
```sql
UPDATE receipt_counters
   SET last_seq = last_seq + 1
 WHERE branch_id = @branchId
RETURNING last_seq;           -- takes the row's exclusive lock until COMMIT/ROLLBACK
```
then `receipt_number = branchCode || lpad(last_seq::text, 7, '0')` and `INSERT INTO payments (…)` in the **same transaction**.

Why this is gapless & duplicate-free:
1. `UPDATE` takes a row lock held to end of txn. A concurrent payment for the same branch blocks on this statement; when we commit it re-reads the committed `last_seq` (READ COMMITTED re-evaluates the row after lock wait) and increments from there → strictly sequential, no duplicates.
2. The counter increment and payment insert commit or roll back **together**. If anything fails (overpayment, validation, constraint, crash, connection loss) the increment rolls back → the number is not consumed → no gap. (A SEQUENCE's `nextval` survives rollback — hence prohibited.)
3. Reversal never touches the counter and never deletes the payment, so a reversed number is never reissued; the counter only moves forward.
4. Backstops: `UNIQUE(receipt_number)`, `UNIQUE(branch_id, receipt_seq)`, `CHECK(number matches seq)`, `CHECK last_seq ≤ 9,999,999`.
5. Works across N instances: the lock lives in PostgreSQL, not in the process.
6. Receipts are numbered by **commit order within the branch**, which may differ from `receivedAt` order if a cashier back-dates. Accepted [A-10].

Minimising contention: the counter lock is the **last** lock taken and held only for one INSERT + COMMIT (all validation/due calculation happens before). A single hot branch therefore serializes at ≈ transaction-commit latency (low ms) — hundreds/minute is trivial; thousands/second is not the target.
Branch codes themselves need not be gapless; only receipt sequences must be.
Audit query (also in tests/ops): per branch `COUNT(*) = MAX(receipt_seq) = receipt_counters.last_seq`.

## 6. Concurrent payment handling

### 6.1 Isolation & lock choice
`READ COMMITTED` + explicit row locks. (REPEATABLE READ/SERIALIZABLE would raise serialization errors under exactly this contention and need retry loops — rejected for simplicity.) `SET LOCAL lock_timeout = '5s'` → 503 `BUSY_RETRY` instead of unbounded waits.

### 6.2 Student-level lock (prevents over-payment)
`SELECT … FROM students WHERE id=@s FOR NO KEY UPDATE` first thing in the txn. All payment **and** reversal writers for that student take this lock, so they run one at a time, even across instances, because the lock is a PostgreSQL row lock. After acquiring it, the txn computes `paid` from committed rows (READ COMMITTED sees everything committed by the previous holder), so `due` is exact. Two simultaneous ৳10,000 payments against ৳10,000 due: A locks, pays, commits; B unblocks, sees due=0, gets 422. (`NO KEY UPDATE` rather than `UPDATE`: still exclusive between writers, but doesn't conflict with the FK `KEY SHARE` locks other inserts take.)
Different students never block each other; only the per-branch counter row is shared (briefly).

### 6.3 Payment transaction
```mermaid
sequenceDiagram
  participant C as Client
  participant API as App instance
  participant DB as PostgreSQL
  C->>API: POST /students/42/payments (Idempotency-Key, amount, branchId)
  API->>API: shape validation (amount int>0, method, receivedAt<=now)
  API->>DB: BEGIN (READ COMMITTED); SET LOCAL lock_timeout
  API->>DB: SELECT student FOR NO KEY UPDATE   (waits if another payment/reversal on same student)
  API->>DB: idempotency lookup (student_id, key)
  alt key already used
    DB-->>API: existing payment
    API-->>C: 200 original receipt (Idempotent-Replay)
  else new
    API->>DB: SELECT branch.code
    API->>DB: SUM non-reversed payments => due
    alt amount > due
      API->>DB: ROLLBACK
      API-->>C: 422 PAYMENT_EXCEEDS_DUE (no receipt consumed)
    else ok
      API->>DB: UPDATE receipt_counters SET last_seq=last_seq+1 RETURNING last_seq  (lock held)
      API->>DB: INSERT payments(receipt_number, ...)
      API->>DB: COMMIT (counter + payment atomically; locks released)
      API->>API: after-commit cache invalidation (best effort)
      API-->>C: 201 receipt
    end
  end
```
Lock order is always **student → counter** (and **student → payment** for reversal) — a fixed order, so no deadlocks between these flows. 40P01/40001 are still mapped to one bounded retry as a belt-and-braces measure.

### 6.4 Rapid repeated clicks / retries
1. UI disables the button in flight.
2. Idempotency key: second request with the same key finds the committed row (the student lock guarantees ordering) and returns the same receipt — no second payment, no second receipt number. `UNIQUE(student_id, idempotency_key)` backstops.
3. Client timeout after the server committed → retry with same key is safe.
4. Without a key (raw API user) two identical rapid POSTs are two legitimate payments — both validated against due. Acknowledged limitation (D-08).
5. Reversal needs no key: it is naturally once-only (§7).

## 7. Reversal transaction
```mermaid
sequenceDiagram
  participant C as Client
  participant API as App instance
  participant DB as PostgreSQL
  C->>API: POST /payments/8/reversal {reason}
  API->>API: reason trimmed, non-empty <=500
  API->>DB: BEGIN
  API->>DB: SELECT student_id, branch_id, amount FROM payments WHERE id=8   (immutable row, unlocked read OK)
  API->>DB: SELECT student FOR NO KEY UPDATE   (serialises with payments & other reversals of that student)
  API->>DB: SELECT 1 FROM payment_reversals WHERE payment_id=8
  alt exists
    API->>DB: ROLLBACK
    API-->>C: 409 ALREADY_REVERSED
  else none
    API->>DB: INSERT payment_reversals(payment_id, branch_id, amount, reason, reversed_at=clock.UtcNow)
    API->>DB: COMMIT
    API->>API: invalidate report cache for (original branch, Dhaka date of reversedAt)
    API-->>C: 201 + updated student totals
  end
  Note over DB: Race backstop: UNIQUE(payment_id). If two txns slip past the check, the loser gets 23505 -> mapped to 409
```
- Payment row untouched → immutable; "reversed" is the existence of the row (immutability triggers make UPDATE/DELETE impossible).
- Reversal never makes due exceed payable (it only restores what was paid), so no overpayment check; the student lock is for consistent concurrent reads/ordering with payments.
- `reversed_at` = server clock → business-date of reversal can't be forged; branch = original payment branch.

## 8. Redis strategy
Principle: **cache-aside, read-through on miss, fail-open** (Redis exceptions are logged and treated as a miss). Never used for locks, counters, balances or payment decisions. All mutating paths read PostgreSQL.

| Data | Key | TTL | Invalidation |
|---|---|---|---|
| Branch list | `fl:branches:v1` | 10 min | delete on `POST /branches` |
| Programs + courses (current fees) | `fl:programs:v1` | 10 min | delete on `POST /programs`, `PATCH /courses` |
| Daily collection (past Dhaka date) | `fl:coll:{branchId}:{yyyy-MM-dd}` | 10 min | delete after commit of a payment (key = branch + Dhaka date of `receivedAt`) or a reversal (key = original branch + Dhaka date of `reversedAt`) |
| Daily collection (today) | same key | 15 s | same (TTL is a safety net) |
| Branch due report | `fl:due:{branchId}` | 60 s | delete after any payment/reversal for a student of that branch, and after admission at that branch |
**Not cached:** student list/details, balances, anything inside a write transaction, admission fee snapshot (always read from DB under `FOR SHARE`, never from cache — otherwise a stale price could be snapshotted).
Invalidate **after commit**; if invalidation fails, TTLs bound staleness (≤15 s today / ≤10 min past). Back-dated payments can legitimately change a past date, hence precise-key invalidation rather than "past = immutable". Stampede: tiny data set; acceptable (optionally `SET NX` mutex later). Serialization: System.Text.Json; key prefix `fl:` + versioned suffix for schema changes. Redis down ⇒ `/health/ready` still OK (degraded flag).

## 9. Bangladesh timezone
- Store `timestamptz` (UTC). npgsql maps to `DateTimeOffset`/UTC `DateTime`; API emits `Z` timestamps. DB session and server TZ never used for business logic (no `now()::date`, no `date_trunc` without explicit zone).
- `BusinessDay.Window(date)`: `from = date 00:00 Asia/Dhaka → UTC`, `to = (date+1) 00:00 Asia/Dhaka → UTC` using `TimeZoneInfo.FindSystemTimeZoneById("Asia/Dhaka")` (fallback `"Bangladesh Standard Time"` on Windows; Docker image installs `tzdata`; ICU invariant mode handled). Bangladesh is UTC+6 with no DST currently, but the tz database is used rather than a hard-coded `+6` so history/future rule changes are honoured. Example: 2026-12-10 → `[2026-12-09T18:00Z, 2026-12-10T18:00Z)`.
- Queries use half-open `>= from AND < to` — a payment at 23:59:59.999 Dhaka and one at 00:00:00.000 next day fall on different days; the 18:00Z boundary is tested.
- Payment on 2026-12-10 23:30 Dhaka (=17:30Z, still 10th) vs 00:30 Dhaka on the 11th (=18:30Z on the 10th UTC) — the second is correctly 11th Dhaka.
- `receivedAt` future check against `IClock.UtcNow` (UTC instants — no TZ ambiguity). Client-supplied values must carry an offset/`Z`; offset-less strings → 400/422.
- UI formats with `Intl` + `timeZone:'Asia/Dhaka'`; "today" for the report date picker computed in Dhaka.

## 10. Deployment & multi-instance
- `Dockerfile` (multi-stage: node builds SPA → copied to `wwwroot`; dotnet publish) → single image listening `http://+:8080`. `docker-compose.yml`: `postgres:16`, `redis:7`, `app` (scalable: `--scale app=3` behind a simple nginx/ports for the concurrency demo). Also documented non-Docker path (local dotnet + vite dev server with `VITE_API_BASE_URL`).
- Env: `ConnectionStrings__Postgres`, `ConnectionStrings__Redis`, `ASPNETCORE_URLS`, frontend build/dev `VITE_API_BASE_URL` (empty = same origin).
- Statelessness: no in-memory counters/locks/caches of record. Startup migrations guarded by `pg_advisory_lock(…)`. Connection pooling sized (`Maximum Pool Size`) ≥ expected concurrent txns; a request waiting on a lock holds one connection, bounded by `lock_timeout`.
- Multi-instance proof is a **test**, not a claim: integration test runs two `WebApplicationFactory` instances against one Postgres and hammers one student & one branch (TEST_PLAN §5); load test can target multiple compose replicas.

## 11. Recommended implementation order (each ≈ 1+ meaningful git commit)
1. Repo scaffold, docker-compose (pg+redis), `.gitignore`, README skeleton, docs committed.
2. Core: `DiscountCalculator`, `ReceiptNumber`, `BusinessDay` **with unit tests first**.
3. DB schema + migrations + triggers/view; integration-test harness (Testcontainers).
4. Catalog: branches (+code allocator, counter), programs/courses, PATCH fee; tests.
5. Admission + preview + snapshot; tests (fee-change invariance).
6. Payments (locks, receipts, idempotency) + concurrency/rollback tests.
7. Reversals + tests.
8. Student list/details; daily collection report + timezone tests.
9. Redis cache + invalidation + fail-open tests.
10. Frontend: shell/TopBar/API client/errors → Setup → Admission → Students/Details → Daily Collection.
11. Bonus: due report; k6 load test + measured results in README.
12. Playwright E2E, README, AI_USAGE.md, final cross-check against assignment, tag.
Given the 2-day deadline: steps 1–10 are the must-haves; 11 only after they are green.
