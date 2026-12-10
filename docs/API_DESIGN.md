# API DESIGN

Base: same origin as UI, `http://localhost:8080` (see DECISIONS D-01). Paths exactly as in the assignment — no `/api` prefix. JSON, camelCase. Money = integer BDT. Timestamps = ISO-8601 UTC (`...Z`). Business dates = `YYYY-MM-DD` (Asia/Dhaka). Ids are numbers.

Items marked **(extra)** are not in the assignment's endpoint list; they are my additions (justified in DECISIONS).

---
## 1. Branches

### `POST /branches` → 201
Req: `{ "name": "Dhaka - Mirpur" }`
Res: `{ "id": 1, "code": "001", "name": "Dhaka - Mirpur", "createdAt": "2026-12-10T09:00:00Z" }`
Rules: name 1–150 chars, trimmed, case-insensitive unique (409 `DUPLICATE_NAME`); code auto-allocated `001…999` (422 `BRANCH_CAPACITY_REACHED` beyond). Creates the receipt counter in the same txn.

### `GET /branches` → 200
`[ { "id":1, "code":"001", "name":"Dhaka - Mirpur", "createdAt":"…" } ]` ordered by name. Cached (ARCH §8).

---
## 2. Programs

### `POST /programs` → 201
```json
{ "name": "Web Development - Spring 2027 Batch",
  "courses": [ {"name":"Frontend","fee":15000}, {"name":"Backend","fee":20000}, {"name":"Database","fee":10000} ] }
```
Res:
```json
{ "id": 1, "name": "Web Development - Spring 2027 Batch", "createdAt":"…",
  "courses": [ {"id":1,"name":"Frontend","fee":15000}, {"id":2,"name":"Backend","fee":20000}, {"id":3,"name":"Database","fee":10000} ] }
```
Rules: name unique (ci) → 409; `courses` ≥1; course names unique within program (ci); `fee` integer 1…10,000,000. Whole program+courses in one txn.

### `GET /programs` → 200
Array of the above shape (programs with their courses showing **current** fees).

---
## 3. Course fee

### `PATCH /courses/{courseId}` → 200
Req: `{ "fee": 18000 }` Res: `{ "id":1, "programId":1, "name":"Frontend", "fee":18000, "updatedAt":"…" }`
Rules: integer 1…10,000,000; 404 unknown course. Only `fee` is patchable. Existing students unaffected (FR-64). Appends `course_fee_history`. Invalidates programs cache.

---
## 4. Admission

### `POST /students` → 201
Header (recommended, UI always sends): `Idempotency-Key: <uuid>`
```json
{ "name":"Rahim Uddin", "mobile":"01712345678", "branchId":1, "programId":1,
  "courseIds":[1,2,3], "discountPercent":10.5 }
```
Res:
```json
{ "id": 42, "name":"Rahim Uddin", "mobile":"01712345678",
  "branch":{"id":1,"name":"Dhaka - Mirpur"}, "program":{"id":1,"name":"Web Development - Spring 2027 Batch"},
  "discountPercent": 10.5, "admittedAt":"2026-12-10T09:30:00Z",
  "courses":[
    {"courseId":1,"name":"Frontend","fee":15000,"discountAmount":1575,"payableAmount":13425},
    {"courseId":2,"name":"Backend","fee":20000,"discountAmount":2100,"payableAmount":17900},
    {"courseId":3,"name":"Database","fee":10000,"discountAmount":1050,"payableAmount":8950} ],
  "totalFee":45000, "totalDiscount":4725, "totalPayable":40275, "totalPaid":0, "totalDue":40275 }
```
Validation:
| Field | Rule | Status |
|---|---|---|
| name | 1–150 trimmed | 422 |
| mobile | `01[3-9]XXXXXXXX`; `+8801…`/`8801…`/spaces/dashes normalised (DECISIONS A-05) | 422 |
| branchId/programId | must exist | 422 `*_NOT_FOUND` |
| courseIds | ≥1, no duplicates, all belong to `programId` | 422 |
| discountPercent | 0–100, ≤2 decimals (101, -1, 5.123 rejected — never silently rounded) | 422 |
| body type errors (string for number, bad JSON) | | 400 |
Replay of same `Idempotency-Key` → returns the original student, `200` + `Idempotent-Replay: true`.

### `POST /students/preview` **(extra)** → 200
Same body (no key, nothing persisted, no locks). Returns the exact `courses[]`, `totalFee`, `totalDiscount`, `totalPayable` that `POST /students` would store. Used by the Admission screen so preview and saved numbers come from *one* algorithm (DECISIONS D-04). Reads current fees from the DB.

---
## 5. Student list

### `GET /students?search=&page=1&pageSize=50` → 200
`search` optional; matches name (case-insensitive contains) **or** mobile (digits, contains/prefix; `+88` stripped). LIKE wildcards escaped. Default sort `admittedAt desc, id desc`. Pagination is an addition (assignment is silent) — default page size 50, max 200.
```json
{ "items":[ {"id":42,"name":"Rahim Uddin","mobile":"01712345678",
             "branch":{"id":1,"name":"Dhaka - Mirpur"},"program":{"id":1,"name":"Web Development - Spring 2027 Batch"},
             "totalPayable":40275,"totalPaid":10000,"totalDue":30275} ],
  "page":1,"pageSize":50,"totalCount":1 }
```
Not cached (balances must be exact).

---
## 6. Student details

### `GET /students/{studentId}` → 200 (404 `STUDENT_NOT_FOUND`)
```json
{ "id":42, "name":"Rahim Uddin", "mobile":"01712345678",
  "branch":{…}, "program":{…}, "discountPercent":10.5, "admittedAt":"…",
  "courses":[ {"courseId":1,"name":"Frontend","fee":15000,"discountAmount":1575,"payableAmount":13425}, … ],
  "totalFee":45000,"totalDiscount":4725,"totalPayable":40275,"totalPaid":10000,"totalDue":30275,
  "payments":[
    {"id":9,"receiptNumber":"0010000007","branch":{"id":1,"name":"Dhaka - Mirpur"},
     "amount":10000,"method":"CASH","receivedAt":"2026-12-10T09:40:00Z","createdAt":"…",
     "status":"ACTIVE","reversal":null},
    {"id":8,"receiptNumber":"0010000006","branch":{…},"amount":500,"method":"BKASH","receivedAt":"…","createdAt":"…",
     "status":"REVERSED",
     "reversal":{"id":3,"reason":"Wrong student","reversedAt":"2026-12-10T10:00:00Z","amount":500}} ],
  "reversals":[ {"id":3,"paymentId":8,"receiptNumber":"0010000006","amount":500,"reason":"Wrong student","reversedAt":"…","branch":{…}} ] }
```
`payments` lists **all** payments (active + reversed) newest first; `reversals` is the separate reversal history (FR-31). Fees shown are the **snapshot**.

---
## 7. Payment

### `POST /students/{studentId}/payments` → 201
Header: `Idempotency-Key: <uuid>` (UI always sends; protects double-click/retry)
```json
{ "branchId":1, "amount":10000, "method":"CASH", "receivedAt":"2026-12-10T09:40:00Z" }
```
`receivedAt` optional (default server now). `branchId` = the top-bar branch (the branch receiving the money; need not be the student's admission branch).
Res:
```json
{ "id":9, "studentId":42, "receiptNumber":"0010000007",
  "branch":{"id":1,"code":"001","name":"Dhaka - Mirpur"},
  "amount":10000,"method":"CASH","receivedAt":"2026-12-10T09:40:00Z","createdAt":"2026-12-10T09:40:01Z",
  "totalPayable":40275,"totalPaid":10000,"totalDue":30275 }
```
Validation:
| Rule | Status / code |
|---|---|
| amount integer ≥1 (10.5, 0, -5 rejected) | 422 `INVALID_AMOUNT` (non-numeric JSON → 400) |
| method ∈ CASH, BKASH, NAGAD, CARD, BANK_TRANSFER (A-06) | 422 |
| branchId exists | 422 `BRANCH_NOT_FOUND` |
| student exists | 404 `STUDENT_NOT_FOUND` |
| `receivedAt` > server now | 422 `RECEIVED_AT_IN_FUTURE` |
| `amount` > current due (incl. due = 0) | **422 `PAYMENT_EXCEEDS_DUE`**, body shows `due` and `amount` |
| Same key + same payload | 200 original receipt, `Idempotent-Replay: true` |
| Same key + different payload | 422 `IDEMPOTENCY_KEY_REUSED` |
| lock wait > 5 s | 503 `BUSY_RETRY` + `Retry-After: 1` |
| receipt capacity (9,999,999) exhausted | 409 `RECEIPT_CAPACITY_EXHAUSTED` (txn rolled back) |
Failed requests consume **no** receipt number (same txn, rolled back).

---
## 8. Reversal

### `POST /payments/{paymentId}/reversal` → 201
Req: `{ "reason":"Entered against wrong student" }` (trim; 1–500 chars; blank → 422 `REASON_REQUIRED`)
Res:
```json
{ "id":3, "paymentId":8, "receiptNumber":"0010000006", "amount":500,
  "reason":"Entered against wrong student", "reversedAt":"2026-12-10T10:00:00Z",
  "branch":{"id":1,"name":"Dhaka - Mirpur"},
  "student":{"id":42,"totalPayable":40275,"totalPaid":9500,"totalDue":30775} }
```
| Case | Status / code |
|---|---|
| payment unknown | 404 `PAYMENT_NOT_FOUND` |
| already reversed (sequential or concurrent) | **409 `ALREADY_REVERSED`** |
| lock timeout | 503 `BUSY_RETRY` |
`reversedAt` is always the server clock. Original receipt number is retained, never reused. The UI treats a 409 from a double click as "already reversed" and just refreshes.

---
## 9. Daily collection

### `GET /branches/{branchId}/collections?date=YYYY-MM-DD` → 200
`date` required, strict calendar date (else 400 `INVALID_DATE`); future dates allowed (empty report). 404 unknown branch.
```json
{ "branch":{"id":1,"code":"001","name":"Dhaka - Mirpur"},
  "date":"2026-12-10","timeZone":"Asia/Dhaka",
  "windowUtc":{"from":"2026-12-09T18:00:00Z","to":"2026-12-10T18:00:00Z"},
  "payments":[ {"paymentId":9,"receiptNumber":"0010000007","studentId":42,"studentName":"Rahim Uddin",
                "amount":10000,"method":"CASH","receivedAt":"2026-12-10T09:40:00Z"} ],
  "reversals":[ {"reversalId":3,"paymentId":8,"receiptNumber":"0010000006","studentId":42,"studentName":"Rahim Uddin",
                 "amount":500,"reason":"…","reversedAt":"2026-12-10T10:00:00Z","originalReceivedAt":"2026-12-09T05:00:00Z"} ],
  "summary":{"paymentCount":1,"grossCollected":10000,"reversalCount":1,"reversedAmount":500,"netCollection":9500,
             "byMethod":[{"method":"CASH","amount":10000,"count":1}]} }
```
- `payments` = payments whose `receivedAt` falls on that Dhaka date at that branch. **Not** marked with later reversal status (so the report for a past date never changes because of a later reversal).
- `reversals` = reversals whose `reversedAt` falls on that Dhaka date and whose original payment's branch is this branch (may reference an earlier day's payment).
- `netCollection = grossCollected − reversedAmount` (may be negative on a day with many reversals of earlier payments).
- Cached (ARCH §8).

---
## 10. Error format & status codes

RFC-7807-style, always JSON, never HTML/stack traces:
```json
{ "type":"https://errors.local/PAYMENT_EXCEEDS_DUE", "title":"Payment exceeds due amount", "status":422,
  "code":"PAYMENT_EXCEEDS_DUE",
  "detail":"Payment of 12000 exceeds the current due of 10000.",
  "errors":[ {"field":"amount","message":"Must not exceed the current due (10000)."} ],
  "traceId":"00-abc…" }
```
`detail` is written for end users and shown by the UI verbatim. `code` drives UI behaviour/i18n.

| Status | Meaning here |
|---|---|
| 200 | read / PATCH / idempotent replay |
| 201 | created (branch, program, student, payment, reversal) |
| 400 | malformed JSON/wrong types/missing required query param |
| 404 | resource not found |
| 409 | conflict: already reversed, duplicate name, receipt capacity |
| 422 | well-formed but violates a rule: validation ranges, overpayment, future `receivedAt`, blank reason |
| 503 | lock timeout / dependency down (Postgres) — retryable |
| 500 | unexpected; generic message + traceId, details only in logs |
Rule of thumb (DECISIONS D-07): **400 = can't parse it; 422 = parsed but not acceptable; 409 = clashes with existing state.**

---
## 11. Bonus

### `GET /branches/{branchId}/due-report` **(bonus; path is my choice)** → 200
```json
{ "branch":{"id":1,"code":"001","name":"Dhaka - Mirpur"},
  "programs":[ {"programId":1,"programName":"Web Development - Spring 2027 Batch",
                "studentCount":120,"totalPayable":4800000,"totalPaid":3100000,"totalDue":1700000} ],
  "grandTotal":{"studentCount":120,"totalPayable":4800000,"totalPaid":3100000,"totalDue":1700000},
  "generatedAt":"2026-12-10T10:05:00Z" }
```
"Students enrolled at the branch" = admission branch (A-08). UI: a "Branch Due" tab. Cached 60 s with invalidation (ARCH §8).

### Load test
No API surface; k6 script (TEST_PLAN §9).

### Misc
`GET /health` (liveness) and `GET /health/ready` (Postgres reachable; Redis reported but non-fatal) **(extra)**.
