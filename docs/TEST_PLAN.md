# TEST PLAN

**Status of every test below: NOT YET WRITTEN / NOT RUN.** Nothing in this plan may be reported as passing until it has actually been executed; results go into README with the real command output.

Tooling: xUnit + FluentAssertions · Testcontainers (real PostgreSQL 16 + Redis 7 — no in-memory fakes for DB behaviour, since locking/constraints are the point) · `WebApplicationFactory` · Vitest + React Testing Library · Playwright · k6. Fixed `IClock` for time tests. Fresh DB per test class (append-only triggers forbid DELETE-based cleanup).

## 1. Unit tests (Core, no I/O)
| ID | Case |
|---|---|
| U-DISC-01 | 87.5 → 88 (T=875, 10%) |
| U-DISC-02 | exactly .5 rounds up for many (T,p) pairs; .49 down; .51 up |
| U-DISC-03 | 0% → 0; 100% → D=T, all payables 0 |
| U-DISC-04 | 2-dp percents: 0.01, 33.33, 99.99, 12.5; >2 dp / negative / >100 rejected |
| U-DISC-05 | property test (random fees 1–10⁷, 1–50 courses, bp 0–10000): Σdiscount_i = D; Σpayable_i = T−D; 0≤d_i≤fee_i; deterministic on repeat and on input reorder (by courseId) |
| U-DISC-06 | worked example 100/100/100 @10.5% → 11/11/10 |
| U-DISC-07 | max values: no overflow (5×10⁸ fee total @100%) |
| U-RCPT-01 | Format(`001`,7)=`0010000007`; Format(`999`,9999999)=`9999999999`; leading zeros kept; length always 10 |
| U-RCPT-02 | seq 0 / 10,000,000 rejected |
| U-TZ-01 | 2026-12-10 → [2026-12-09T18:00Z, 2026-12-10T18:00Z) |
| U-TZ-02 | instants 17:59:59.999Z / 18:00:00Z (10th vs 11th Dhaka) |
| U-TZ-03 | result identical when process TZ forced to UTC, America/Los_Angeles, Pacific/Kiritimati |
| U-TZ-04 | leap day 2028-02-29; year boundary 2026-12-31→2027-01-01 |
| U-VAL-01 | mobile normalisation/validation table; name trim; reason blank/whitespace; amount int rules; method enum |
| U-IDEM-01 | same key + different payload detection |

## 2. Integration tests — API & validation (real DB)
| ID | Case | Expect |
|---|---|---|
| I-BR-01 | create/list branches; codes 001,002 sequential; duplicate name (case-insens.) | 201 / 409 |
| I-BR-02 | 1000th branch | 422 capacity |
| I-BR-03 | concurrent creation of 20 branches → unique codes 001…020, 20 counters | pass |
| I-PR-01 | create program+courses; duplicate program/course names; empty courses; fee 0/neg/10⁷+1 | 201/409/422 |
| I-CR-01 | PATCH fee valid/invalid/unknown id | 200/422/404 |
| I-AD-01 | admission happy path, totals & per-course snapshot rows persisted | 201 |
| I-AD-02 | course from other program; duplicate courseIds; empty courseIds; unknown branch/program | 422 |
| I-AD-03 | discountPercent 101, -1, 5.123, "abc"(→400) | 422/400 |
| I-AD-04 | preview result == saved result for same body (property over random inputs) | equal |
| I-AD-05 | admission atomicity: fault injected after student insert (e.g. violating constraint on 2nd course) → no student, no partial lines | rollback |
| I-AD-06 | same Idempotency-Key twice (sequential & parallel ×20) → exactly one student | 1 row |
| I-ST-01 | list totals correct; search by name (case-insens.), by mobile (prefix/contains/+88), `%`/`_` literal; pagination | pass |
| I-ST-02 | details: snapshot, payments (active+reversed), reversals list | pass |
| I-PAY-01 | valid payment → 201, receipt `BBB0000001`, totals update | pass |
| I-PAY-02 | amount 0/-1/10.5/"x"; bad method; unknown branch/student | 422/400/404 |
| I-PAY-03 | amount = due OK (due→0); then any amount | 201 then 422 |
| I-PAY-04 | amount = due+1 | 422 `PAYMENT_EXCEEDS_DUE`, **counter unchanged** |
| I-PAY-05 | `receivedAt` now OK; now+1s → 422; far past OK | pass |
| I-PAY-06 | payment at branch B for student admitted at branch A: receipt uses B's code; counter B only | pass |
| I-REV-01 | reverse → 201; paid decreases; due increases; payment row byte-identical | pass |
| I-REV-02 | reverse twice → 409 | 409 |
| I-REV-03 | blank / whitespace / missing reason | 422 |
| I-REV-04 | unknown payment | 404 |
| I-REV-05 | after reversal, new payment can use restored due; its receipt = next number, not the reversed one | pass |
| I-FEE-01 | **PATCH course fee after admission → student totals/course lines/due unchanged; new admission uses new fee** | pass |
| I-IMM-01 | raw SQL `UPDATE/DELETE/TRUNCATE` on payments, payment_reversals, students, student_courses → trigger error | error |
| I-DB-01 | constraint tests: `receipt_number` dup, `(branch,seq)` dup, 2nd reversal row, reversal with mismatching branch/amount, payable arithmetic, blank reason | DB rejects |
| I-ERR-01 | every error response is JSON ProblemDetails with `code`; 500 hides internals | pass |

## 3. Financial calculation tests (end-to-end numbers)
Admission with fees 15000/20000/10000 @10.5% → 1575/2100/1050 (Σ 4725). Awkward cases: 3×100 @10.5%, 3×1 @50% (D=2 → 1/1/0 by id order), single course @33.33%, @100%, @0%. Assert DB sums equal students row. Payments & reversals sequences with expected due after each step.

## 4. Receipt-number tests
| ID | Case |
|---|---|
| R-01 | 500 concurrent successful payments (different students, one branch, 2 app instances) → receipt_seq set = {1..500} exactly, no dup, no gap |
| R-02 | mix of 400 valid + 100 overpayments (422) concurrently → seqs of successes = {1..N}, `receipt_counters.last_seq = N` |
| R-03 | injected failure after counter update but before commit (test hook / killed txn) → counter unchanged |
| R-04 | branch isolation: payments at branches 1 and 2 interleaved → each branch gapless from 1; prefixes correct |
| R-05 | reversed payment's number remains; next payment gets max+1 |
| R-06 | counter at 9,999,999 → next payment fails cleanly (409), nothing written; 10-digit invariant |
| R-07 | audit SQL `COUNT=MAX=last_seq` per branch run after every concurrency test |

## 5. Concurrency tests (≥2 app instances via two `WebApplicationFactory`s on one Postgres)
| ID | Case | Expect |
|---|---|---|
| C-01 | 2 simultaneous payments, each = full due | exactly 1×201, 1×422 |
| C-02 | 50 simultaneous payments of 100 on due=1000 | exactly 10 succeed, total paid = 1000, never > payable |
| C-03 | same as C-02 split across both instances | same |
| C-04 | 20 simultaneous reversals of one payment (both instances) | exactly 1×201, 19×409, one reversal row |
| C-05 | payment racing reversal on same student (due=0 + reversal frees 500; payment of 500 racing) | final paid ≤ payable always; outcomes consistent with some serial order |
| C-06 | 20 parallel identical requests with same Idempotency-Key | 1 payment, 1 receipt, all callers get same body |
| C-07 | different students parallel → no cross-blocking beyond counter (latency sanity) | pass |
| C-08 | lock timeout: hold student lock in a separate connection >5 s → 503 `BUSY_RETRY`, nothing consumed | pass |
| C-09 | invariant sweep after each test: for every student `0 ≤ paid ≤ payable`; counters gapless |
Repeat C-02/C-04 loops (e.g. 20 iterations) to shake out flakiness. Use `Barrier`/`TaskCompletionSource` to release requests simultaneously.

## 6. Reversal tests
Covered by I-REV-*, C-04, C-05, I-IMM-01 plus: reversal reported on reversal date at **original** branch though reversed from another branch's UI; reversing a payment from a previous Dhaka day.

## 7. Timezone & report tests
| ID | Case |
|---|---|
| T-01 | payment received 2026-12-10T17:59:59Z → report 10th; 18:00:00Z → report 11th |
| T-02 | payment 10th, reversed 11th: 10th report unchanged (payment listed, no reversal); 11th report shows reversal, net negative |
| T-03 | reversal appears under the original payment's branch even when issued while "UI branch" differs (branch comes from payment) |
| T-04 | back-dated payment (receivedAt yesterday) appears on yesterday's report and the cached report is invalidated |
| T-05 | totals/byMethod correct; empty day → zeros, 200; future date → 200 empty; invalid dates (`2026-02-30`, `2026-1-1`, missing) → 400 |
| T-06 | run suite with `TZ=UTC`, `TZ=America/New_York`, `TZ=Asia/Tokyo` (process env) and Postgres session TZ changed → identical results |
| T-07 | UI: browser TZ forced to America/Los_Angeles (Playwright `timezoneId`) → displayed times still Dhaka |
| T-08 | year/leap boundaries |

## 8. Redis / cache tests
Hit after miss; TTL set; invalidation on branch create, program create, course PATCH, payment, reversal, admission (due report); keys scoped per branch/date; **Redis stopped → all endpoints still correct (fail-open), no 500**; payments/balances never served from cache (change DB directly in test, student endpoint reflects it); admission snapshot uses DB fee even if cache holds stale programs.

## 9. Load testing strategy (bonus)
- k6 script `load/payments.js`: setup creates 1 branch (or N), program, S students with large due (via real API). Scenarios: (a) **spread** – VUs pay random students; (b) **hot student** – all VUs hit one student with small amounts (expects clean 201/422 mix); (c) **hot branch** — ramps to ≥ 500 payments/min per branch (assignment: "hundreds per minute"), ideally against 2–3 compose replicas. Mixed read traffic (list/details/report).
- Checks: no 5xx; every response either 201/422/409/503 as designed; thresholds on p95 latency.
- **Post-run verifier** (SQL file, run by the script wrapper): receipt gaps = 0, duplicates = 0, no student with paid > payable, Σ counters = payment counts.
- README records real numbers only: machine spec, command, VU/duration, RPS, p50/p95/p99, error rate, verifier output. If it hasn't been run, README says so.

## 10. Frontend unit/component tests (Vitest + RTL)
datetime formatting (Dhaka) under different `TZ`; money formatting; ApiError mapping (network error, 422 field errors, 409, 500, non-JSON); Admission preview rendering; payment form disables on submit and reuses key; reversal dialog requires reason; ErrorBoundary fallback.

## 11. UI end-to-end (Playwright, against real stack in compose)
1. Create branch + program with 3 courses (Setup).  2. Admit student with 2 courses @ discount; preview equals saved.  3. Edit course fee → existing student unchanged.  4. Pay partially → receipt shown, due updates.  5. Overpay → friendly message (no blank page).  6. Reverse with reason (empty reason blocked) → history shows both; reverse again blocked/409 message.  7. Double-click Pay → one payment.  8. Switch top-bar branch → payment receipt has other branch prefix.  9. Daily collection shows payment + reversal.  10. Browser timezone ≠ Dhaka → times shown Dhaka.  11. Backend stopped → visible error banner.  12. Search by name & mobile.  13. (bonus) Branch Due screen.

## 12. Exit criteria
All of §1–§8 green on a clean `docker compose up`; invariants sweep clean; load-test verifier clean; assignment checklist in REQUIREMENTS §3 fully ticked with evidence links; results pasted into README (real outputs only).
