# REQUIREMENTS — Student Fee & Due Ledger

Source of truth: the assignment text supplied by the user (Onnorokom Projukti Limited take-home). Section numbers `§n` below refer to that text.
Legend: **[EXP]** = explicit in the assignment · **[DEC]** = my design decision/interpretation (see `DECISIONS.md`) · **[M]** mandatory · **[B]** bonus.

Deadline: **12 Dec 2026, 23:59:59 Asia/Dhaka** (§12). Today is 10 Dec 2026 → ~2 days. Scope must stay tight.

---

## 1. Functional requirements

### 1.1 Setup / Administration (§2A)
| ID | Requirement | Src |
|----|-------------|-----|
| FR-01 | Create branches (UI + `POST /branches`), list (`GET /branches`) | EXP [M] |
| FR-02 | Create program together with its courses (each course has a whole-number fee) (`POST /programs`), list (`GET /programs`) | EXP [M] |
| FR-03 | Update a course fee (`PATCH /courses/{courseId}`) — never alters existing students' snapshots | EXP [M] |
| FR-04 | Branch dropdown at top of UI selects the branch that *receives* payments | EXP [M] |

### 1.2 Student admission (§2B)
| ID | Requirement | Src |
|----|-------------|-----|
| FR-10 | Capture student name + mobile number | EXP [M] |
| FR-11 | Student registers at **one** branch, enrolls in **one** program, selects **≥1** courses of that program | EXP (≥1 is [DEC]) |
| FR-12 | Optional percentage discount 0–100, max 2 decimals | EXP [M] |
| FR-13 | Show course-wise fee, discount, payable **before saving** | EXP [M] |
| FR-14 | Persist admission atomically with fee/discount/payable snapshots per course | EXP+[DEC] |

### 1.3 Student list (§2C)
| ID | Requirement | Src |
|----|-------------|-----|
| FR-20 | List all students: program, total payable, total paid, total due | EXP [M] |
| FR-21 | Search by name or mobile number | EXP [M] |

### 1.4 Student details & payments (§2D, §5, §6)
| ID | Requirement | Src |
|----|-------------|-----|
| FR-30 | Course-wise fee/discount/payable; total paid and due | EXP [M] |
| FR-31 | Full payment history and full reversal history | EXP [M] |
| FR-32 | Payment form: amount (whole number) + payment method | EXP [M] |
| FR-33 | Payment may be taken at any branch (the selected top-bar branch) | EXP [M] |
| FR-34 | Every payment gets a receipt number (see §1.6) | EXP [M] |
| FR-35 | Payment > current due → HTTP **422** | EXP [M] |
| FR-36 | `receivedAt` must not be in the future | EXP [M] |
| FR-37 | Reverse button per payment; reason mandatory | EXP [M] |
| FR-38 | Payments cannot be edited/deleted; reversal only; each payment reversible once; second attempt → HTTP **409** | EXP [M] |
| FR-39 | Reversed payments don't count in paid amount; complete audit trail preserved | EXP [M] |

### 1.5 Daily collection (§2E, §7)
| ID | Requirement | Src |
|----|-------------|-----|
| FR-40 | Select branch + date → report (`GET /branches/{branchId}/collections?date=YYYY-MM-DD`) | EXP [M] |
| FR-41 | Payments counted on the Asia/Dhaka date of `receivedAt` | EXP [M] |
| FR-42 | Reversals counted on the Asia/Dhaka date the reversal actually happened | EXP [M] |
| FR-43 | Reversal reported against the **original payment's branch** | EXP [M] |
| FR-44 | A past day's report is not altered by a later-dated reversal | EXP [M] |

### 1.6 Receipts (§5)
| ID | Requirement | Src |
|----|-------------|-----|
| FR-50 | Per-branch, sequential, **10-digit** receipt numbers | EXP [M] |
| FR-51 | Number identifies its branch | EXP [M] |
| FR-52 | No gaps, no duplicates; failed payments consume no number; reversed payments' numbers never reused; safe under concurrency | EXP [M] |
| FR-53 | Must NOT use a PostgreSQL SEQUENCE; use row locking + DB transaction counter | EXP [M] |

### 1.7 Financial rules (§4)
| ID | Requirement | Src |
|----|-------------|-----|
| FR-60 | All money is whole numbers | EXP [M] |
| FR-61 | `totalDiscount = round_half_up(totalFee × discountPercent / 100)` (87.5→88) | EXP [M] |
| FR-62 | Course-wise discount allocation summing exactly to totalDiscount | gap → [DEC] (see DECISIONS D-03) |
| FR-63 | `due = totalPayable − Σ non-reversed payments` | EXP [M] |
| FR-64 | Later course-fee changes never alter existing students' fee/discount/payable/due | EXP [M] |

### 1.8 Bonus (§11)
| ID | Requirement | Src |
|----|-------------|-----|
| BR-01 | Branch due report: total due of all students enrolled at a branch, grouped by program | EXP [B] |
| BR-02 | Load-test script + **actual** measured results in README | EXP [B] |

---

## 2. Non-functional requirements

| ID | Requirement | Src |
|----|-------------|-----|
| NFR-01 | Stack: .NET 8+/C#, React 18+/TypeScript, PostgreSQL, Redis; ORM free choice | EXP |
| NFR-02 | No login/auth | EXP |
| NFR-03 | Correct under many simultaneous cashiers; hundreds of payments per minute | EXP |
| NFR-04 | Correct with **multiple app instances** → all coordination in PostgreSQL (txns, row locks, constraints); nothing in process memory | EXP |
| NFR-05 | Same-student operations serialized; payment/reversal never yield inconsistent balances | EXP |
| NFR-06 | Rapid double-click must not create duplicate payment/reversal | EXP |
| NFR-07 | Timestamps stored in UTC; business dates and report boundaries computed in Asia/Dhaka (UTC+6); server TZ irrelevant | EXP |
| NFR-08 | UI shows all dates/times in Bangladesh time regardless of browser TZ | EXP |
| NFR-09 | All errors human-understandable; no blank pages; not console-only | EXP |
| NFR-10 | Every operation reachable from UI (no Postman/DB needed) | EXP |
| NFR-11 | Redis used as cache only — never authoritative for payments, balances, receipt counters or locks; document what/TTL/invalidation | EXP |
| NFR-12 | App runs at `http://localhost:8080` | EXP |
| NFR-13 | Postgres + Redis connection strings via env vars; frontend → backend URL via env var | EXP |
| NFR-14 | README lets a developer run the app | EXP |
| NFR-15 | Repo layout `backend/`, `frontend/`; docs `README.md`, `DECISIONS.md`, `AI_USAGE.md` | EXP |
| NFR-16 | Meaningful incremental git commits (not one giant commit) | EXP |
| NFR-17 | Immutability of payments/reversals enforced at DB level too (defence in depth) | [DEC] |
| NFR-18 | No fake/mock data replacing real backend behaviour | user rule |

---

## 3. Requirement checklist (mandatory vs optional)

Status column is the *planning* status; nothing is implemented or tested yet.

| # | Item | Class | Where planned |
|---|------|-------|---------------|
| 1 | Branch create/list API + UI | M | API §1, DB `branches` |
| 2 | Program+courses create/list API + UI | M | API §2 |
| 3 | PATCH course fee API + UI | M | API §3 |
| 4 | Student admission API + UI w/ preview | M | API §4 |
| 5 | Student list (+ totals, search) | M | API §5 |
| 6 | Student details (+ histories) | M | API §6 |
| 7 | Payment API + form | M | API §7 |
| 8 | Reversal API + button + mandatory reason | M | API §8 |
| 9 | Daily collection API + screen | M | API §9 |
| 10 | Whole-number money, 0–100/2dp percent, half-up rounding | M | ARCH §4, DB |
| 11 | Fee snapshot immutability | M | DB §5 |
| 12 | 422 on overpayment, 409 on double reversal | M | API §10 |
| 13 | Gapless per-branch 10-digit receipts, no SEQUENCE | M | ARCH §5 |
| 14 | Row-lock concurrency, multi-instance safe | M | ARCH §6 |
| 15 | Double-click protection (payment + reversal) | M | ARCH §6.4 |
| 16 | Asia/Dhaka reporting; UTC storage; UI BD time | M | ARCH §9 |
| 17 | `receivedAt` not in future | M | API §7 |
| 18 | Redis caching documented | M | ARCH §8 |
| 19 | Friendly errors / no blank pages | M | ARCH §3.4 |
| 20 | Run on :8080; env-var config | M | ARCH §10 |
| 21 | README.md, DECISIONS.md, AI_USAGE.md | M | implementation phase (DECISIONS.md written now) |
| 22 | Incremental commits | M | order in ARCH §11 |
| 23 | Branch due report (grouped by program) | **B** | API §11 |
| 24 | Load-test script + real results in README | **B** | TEST_PLAN §9 |

## 4. Things the assignment does NOT define (not invented — carried to DECISIONS.md as open items)
payment-method list · mobile-number format · receipt number layout · course→discount allocation · duplicate-student policy · whether `receivedAt` is client-supplied or defaulted · whether students can be edited · pagination · course fee lower bound · rounding of `discountPercent` input beyond 2 dp (→ reject) · what the daily report must contain beyond "collection" · whether a reversal has its own receipt number.
