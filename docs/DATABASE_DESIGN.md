# DATABASE DESIGN — PostgreSQL 16

Conventions: ids `bigint GENERATED ALWAYS AS IDENTITY` (gaps are fine for ids — **only receipt numbers must be gapless**). Money = `bigint` whole BDT (taka), never `numeric/float/money`. Timestamps = `timestamptz` (stored UTC). Percent = `numeric(5,2)`. Business dates are never stored as timestamps-with-guess; they are derived at query time via Asia/Dhaka boundaries.

## 1. Entity relationships

- Branch 1—N Student (admission branch) · Branch 1—1 ReceiptCounter · Branch 1—N Payment (branch that *received* it)
- Program 1—N Course · Program 1—N Student
- Student 1—N StudentCourse (snapshot rows) · Course 1—N StudentCourse (reference only)
- Student 1—N Payment · Payment 1—0..1 PaymentReversal
- Course 1—N CourseFeeHistory (audit, my addition)

## 2. ERD

```mermaid
erDiagram
  branches ||--|| receipt_counters : "has"
  branches ||--o{ students : "admits at"
  branches ||--o{ payments : "receives"
  branches ||--o{ payment_reversals : "reported against"
  programs ||--o{ courses : "contains"
  programs ||--o{ students : "enrolled in"
  students ||--o{ student_courses : "snapshot lines"
  courses  ||--o{ student_courses : "selected as"
  courses  ||--o{ course_fee_history : "audit"
  students ||--o{ payments : "pays"
  payments ||--o| payment_reversals : "reversed by (max 1)"

  branches { bigint id PK
    char3 code UK
    varchar name UK_ci
    timestamptz created_at }
  branch_code_allocator { smallint id PK "always 1"
    int last_code "0..999" }
  receipt_counters { bigint branch_id PK,FK
    bigint last_seq "0..9999999" }
  programs { bigint id PK
    varchar name UK_ci
    timestamptz created_at }
  courses { bigint id PK
    bigint program_id FK
    varchar name "UK per program"
    bigint fee "CHECK > 0"
    timestamptz created_at
    timestamptz updated_at }
  course_fee_history { bigint id PK
    bigint course_id FK
    bigint old_fee
    bigint new_fee
    timestamptz changed_at }
  students { bigint id PK
    varchar name
    varchar mobile
    bigint branch_id FK
    bigint program_id FK
    numeric discount_percent "5,2"
    bigint total_fee
    bigint discount_amount
    bigint total_payable
    uuid idempotency_key UK
    timestamptz admitted_at }
  student_courses { bigint id PK
    bigint student_id FK
    bigint course_id FK
    bigint program_id FK
    bigint fee_amount "snapshot"
    bigint discount_amount "allocated"
    bigint payable_amount }
  payments { bigint id PK
    bigint student_id FK
    bigint branch_id FK
    bigint receipt_seq
    char10 receipt_number UK
    bigint amount "CHECK > 0"
    text method
    timestamptz received_at
    timestamptz created_at
    uuid idempotency_key }
  payment_reversals { bigint id PK
    bigint payment_id FK,UK
    bigint branch_id FK
    bigint amount
    varchar reason "NOT blank"
    timestamptz reversed_at }
```

## 3. DDL (reference design — becomes the first EF Core migration / raw SQL in implementation phase)

```sql
-- ===== reference data =====
CREATE TABLE branches (
  id          bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  code        char(3)      NOT NULL UNIQUE CHECK (code ~ '^[0-9]{3}$' AND code <> '000'),
  name        varchar(150) NOT NULL CHECK (btrim(name) <> ''),
  created_at  timestamptz  NOT NULL DEFAULT now()
);
CREATE UNIQUE INDEX ux_branches_name_ci ON branches (lower(name));

-- singleton row, locked FOR UPDATE only when a branch is created (rare)
CREATE TABLE branch_code_allocator (
  id        smallint PRIMARY KEY CHECK (id = 1),
  last_code int NOT NULL CHECK (last_code BETWEEN 0 AND 999)
);
INSERT INTO branch_code_allocator VALUES (1, 0);

CREATE TABLE receipt_counters (
  branch_id bigint PRIMARY KEY REFERENCES branches(id),
  last_seq  bigint NOT NULL DEFAULT 0 CHECK (last_seq BETWEEN 0 AND 9999999)
);

CREATE TABLE programs (
  id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  name varchar(200) NOT NULL CHECK (btrim(name) <> ''),
  created_at timestamptz NOT NULL DEFAULT now()
);
CREATE UNIQUE INDEX ux_programs_name_ci ON programs (lower(name));

CREATE TABLE courses (
  id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  program_id bigint NOT NULL REFERENCES programs(id),
  name varchar(150) NOT NULL CHECK (btrim(name) <> ''),
  fee  bigint NOT NULL CHECK (fee > 0 AND fee <= 10000000),
  created_at timestamptz NOT NULL DEFAULT now(),
  updated_at timestamptz NOT NULL DEFAULT now(),
  UNIQUE (id, program_id)                       -- target for composite FK
);
CREATE UNIQUE INDEX ux_courses_program_name_ci ON courses (program_id, lower(name));

CREATE TABLE course_fee_history (               -- audit of PATCH /courses
  id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  course_id bigint NOT NULL REFERENCES courses(id),
  old_fee bigint NOT NULL, new_fee bigint NOT NULL,
  changed_at timestamptz NOT NULL DEFAULT now()
);

-- ===== admission =====
CREATE TABLE students (
  id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  name varchar(150) NOT NULL CHECK (btrim(name) <> ''),
  mobile varchar(11) NOT NULL CHECK (mobile ~ '^01[3-9][0-9]{8}$'),  -- normalised, see DECISIONS A-05
  branch_id  bigint NOT NULL REFERENCES branches(id),
  program_id bigint NOT NULL REFERENCES programs(id),
  discount_percent numeric(5,2) NOT NULL CHECK (discount_percent BETWEEN 0 AND 100),
  total_fee        bigint NOT NULL CHECK (total_fee > 0),
  discount_amount  bigint NOT NULL,
  total_payable    bigint NOT NULL,
  idempotency_key  uuid UNIQUE,                 -- double-submit guard for admission
  admitted_at timestamptz NOT NULL DEFAULT now(),
  CHECK (discount_amount BETWEEN 0 AND total_fee),
  CHECK (total_payable = total_fee - discount_amount),
  UNIQUE (id, program_id)                       -- target for composite FK
);
CREATE INDEX ix_students_branch  ON students (branch_id);
CREATE INDEX ix_students_program ON students (program_id);
CREATE INDEX ix_students_mobile  ON students (mobile text_pattern_ops);
CREATE INDEX ix_students_name_ci ON students (lower(name) text_pattern_ops);
-- optional: CREATE EXTENSION pg_trgm; GIN (lower(name) gin_trgm_ops) for '%q%' search

CREATE TABLE student_courses (                  -- the FEE SNAPSHOT
  id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  student_id bigint NOT NULL,
  course_id  bigint NOT NULL,
  program_id bigint NOT NULL,
  fee_amount      bigint NOT NULL CHECK (fee_amount > 0),
  discount_amount bigint NOT NULL,
  payable_amount  bigint NOT NULL,
  CHECK (discount_amount BETWEEN 0 AND fee_amount),
  CHECK (payable_amount = fee_amount - discount_amount),
  UNIQUE (student_id, course_id),
  FOREIGN KEY (student_id, program_id) REFERENCES students(id, program_id),
  FOREIGN KEY (course_id,  program_id) REFERENCES courses(id,  program_id)  -- course must belong to the student's program
);
CREATE INDEX ix_student_courses_student ON student_courses (student_id);

-- ===== payments =====
CREATE TABLE payments (
  id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  student_id bigint NOT NULL REFERENCES students(id),
  branch_id  bigint NOT NULL REFERENCES branches(id),     -- branch that RECEIVED the money
  receipt_seq    bigint   NOT NULL CHECK (receipt_seq BETWEEN 1 AND 9999999),
  receipt_number char(10) NOT NULL UNIQUE CHECK (receipt_number ~ '^[0-9]{10}$'),
  amount bigint NOT NULL CHECK (amount > 0),
  method text   NOT NULL CHECK (method IN ('CASH','BKASH','NAGAD','CARD','BANK_TRANSFER')),
  received_at timestamptz NOT NULL,                       -- business time, UTC
  created_at  timestamptz NOT NULL DEFAULT now(),         -- system insert time
  idempotency_key uuid,
  UNIQUE (branch_id, receipt_seq),                        -- 2nd line of defence vs duplicates
  CHECK (substring(receipt_number from 4)::bigint = receipt_seq),
  UNIQUE (id, branch_id, amount),                         -- target for reversal composite FK
  UNIQUE (student_id, idempotency_key)                    -- NULLs allowed, distinct
);
CREATE INDEX ix_payments_student        ON payments (student_id);
CREATE INDEX ix_payments_branch_received ON payments (branch_id, received_at);

CREATE TABLE payment_reversals (
  id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  payment_id bigint NOT NULL UNIQUE,                      -- <== "reverse only once" enforced by the DB
  branch_id  bigint NOT NULL,                             -- = original payment's branch
  amount     bigint NOT NULL,                             -- = original payment's amount
  reason varchar(500) NOT NULL CHECK (btrim(reason) <> ''),
  reversed_at timestamptz NOT NULL,                       -- server clock, never client-supplied
  FOREIGN KEY (payment_id, branch_id, amount) REFERENCES payments(id, branch_id, amount)
);
CREATE INDEX ix_reversals_branch_reversed ON payment_reversals (branch_id, reversed_at);
```

### Immutability triggers (defence in depth, NFR-17)
```sql
CREATE FUNCTION forbid_mutation() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN RAISE EXCEPTION '% on % is not allowed (append-only table)', TG_OP, TG_TABLE_NAME USING ERRCODE='P0001'; END $$;

-- applied to: payments, payment_reversals, students, student_courses, course_fee_history
CREATE TRIGGER trg_no_upd_del BEFORE UPDATE OR DELETE ON payments
  FOR EACH ROW EXECUTE FUNCTION forbid_mutation();
CREATE TRIGGER trg_no_trunc BEFORE TRUNCATE ON payments
  FOR EACH STATEMENT EXECUTE FUNCTION forbid_mutation();
-- (same pair for the other four tables)
```
`courses` (fee/updated_at) and `receipt_counters`/`branch_code_allocator` are intentionally mutable. Test note: because of these triggers, integration tests get a fresh DB per test class (Testcontainers) rather than `DELETE`-based cleanup.

### Cross-row invariant (can't be a plain CHECK)
`students.total_fee/discount_amount/total_payable` == `Σ student_courses.fee/discount/payable`. Enforced by the single admission transaction + one `DEFERRABLE INITIALLY DEFERRED` constraint trigger on `student_courses` that re-sums and raises on mismatch; also asserted in tests.

### Derived balances (no stored running totals)
```sql
CREATE VIEW v_student_balances AS
SELECT s.id AS student_id, s.total_payable,
       COALESCE(SUM(p.amount) FILTER (WHERE r.id IS NULL), 0) AS total_paid,
       s.total_payable - COALESCE(SUM(p.amount) FILTER (WHERE r.id IS NULL), 0) AS total_due
FROM students s
LEFT JOIN payments p ON p.student_id = s.id
LEFT JOIN payment_reversals r ON r.payment_id = p.id
GROUP BY s.id;
```
**Why derived, not a stored `paid_total`:** a cached counter can drift; the ledger (payments + reversals) is the single truth and the per-student lock already serializes writers. Cost is a small indexed aggregate per student — fine at this scale (see risk R-09 for the escape hatch).

## 4. Constraint/index rationale
| Rule | Enforced by |
|------|-------------|
| Receipt unique globally and per branch | `UNIQUE(receipt_number)`, `UNIQUE(branch_id, receipt_seq)` |
| Receipt branch-prefixed, 10 digits, matches seq | `CHECK` regex + `CHECK substring = seq` |
| Counter can't exceed 7 digits | `CHECK last_seq <= 9999999` → payment txn fails & rolls back (no number consumed) |
| One reversal per payment | `UNIQUE(payment_id)` (backstop for the lock) |
| Reversal branch/amount can't diverge from payment | composite FK |
| Course belongs to student's program | composite FKs on `student_courses` |
| Payable arithmetic | row `CHECK`s |
| Payment/reversal immutable | triggers (+ app never issues UPDATE/DELETE) |
| Daily report speed | `(branch_id, received_at)`, `(branch_id, reversed_at)` |
| Student search | prefix btree indexes (+ optional trigram) |
| Duplicate-click guard | `UNIQUE(student_id, idempotency_key)`, `students.idempotency_key` |

## 5. Historical fee snapshot strategy
- `courses.fee` is the **current price list** only.
- At admission, inside one transaction, per selected course we insert a `student_courses` row copying `fee_amount` (read from `courses` under `FOR SHARE`), plus allocated `discount_amount` and `payable_amount`; and the totals into `students`.
- Every student read (list/details/due) uses `students.*` and `student_courses.*` — **never joins `courses.fee`**. Therefore `PATCH /courses/{id}` cannot affect any existing student's fee, discount, payable or due (FR-64). Verified by test FIN-FEE-01.
- `course_fee_history` records who/when for price changes (audit only).

## 6. Payment & reversal data model
- A payment is one immutable row. "Reversed" is **not a column** — it is the *existence* of a `payment_reversals` row. So nothing ever UPDATEs a payment.
- Reversal row carries: reason, `reversed_at` (server UTC), `branch_id`/`amount` copied (and FK-verified) from the original so branch reports need no join.
- Paid = Σ payments with no reversal. Original receipt number stays on the payment forever; the counter only moves forward, so it can never be reissued.
- Reversals do **not** consume a receipt number [DEC A-09].

## 7. Receipt counters
`receipt_counters` row is created in the same transaction as the branch. `branch_code_allocator` row is locked only for branch creation: `UPDATE ... SET last_code = last_code+1 RETURNING last_code` (fails via CHECK past 999 → "branch capacity reached"). Details in `TECHNICAL_ARCHITECTURE.md §5`.

## 8. Reporting queries (shape)
```sql
-- payments for 2026-12-10 Dhaka  =>  [2026-12-09T18:00:00Z, 2026-12-10T18:00:00Z)
SELECT ... FROM payments p JOIN students s ON s.id=p.student_id
WHERE p.branch_id=@b AND p.received_at >= @fromUtc AND p.received_at < @toUtc
ORDER BY p.received_at, p.id;

SELECT ... FROM payment_reversals r JOIN payments p ON p.id=r.payment_id ...
WHERE r.branch_id=@b AND r.reversed_at >= @fromUtc AND r.reversed_at < @toUtc;
```
Half-open interval; `@fromUtc/@toUtc` are computed in the app from the Dhaka date (never `date_trunc` in server TZ).

Branch due report (bonus):
```sql
SELECT pr.id, pr.name, COUNT(*) AS students, SUM(b.total_payable) payable, SUM(b.total_paid) paid, SUM(b.total_due) due
FROM students s JOIN v_student_balances b ON b.student_id=s.id JOIN programs pr ON pr.id=s.program_id
WHERE s.branch_id=@b GROUP BY pr.id, pr.name ORDER BY pr.name;
```
"Enrolled at a branch" = student's **admission branch** [DEC A-08].

## 9. Migrations
EF Core migrations (code-first) + a raw-SQL migration step for triggers/view/constraint trigger. Applied at startup under `pg_advisory_lock` so N instances starting together don't race.
