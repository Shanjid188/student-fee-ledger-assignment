
## 8. Implementation notes (Phase 2)
- **Locking:** every payment/reversal runs in one READ COMMITTED transaction: `SET LOCAL lock_timeout='5s'` → `SELECT … FROM students WHERE id=@s FOR NO KEY UPDATE` → (payment) due check, `UPDATE receipt_counters … RETURNING`, insert → commit. Reversal takes the same student lock, so payment/reversal on one student serialise; different students only share the short per-branch counter row lock. Verified with concurrent tests, not just reasoning.
- **Error codes:** `INVALID_AMOUNT`, `RECEIVED_AT_IN_FUTURE`, `PAYMENT_EXCEEDS_DUE` (422); `ALREADY_REVERSED`, `DUPLICATE_NAME`, `RECEIPT_CAPACITY_EXHAUSTED` (409). Money request fields are parsed as decimal so `10.5` is a 422 rule violation while `"abc"` is a 400 parse error.
- **Payment idempotency** is checked *inside* the student lock (race-free); admission idempotency uses the unique key and replays on a unique violation.
- **Redis:** cache-aside for branches, programs (60 s), collection and due reports (15 s); keys deleted after commit. Students, balances and snapshots are never cached. `RedisCacheStore` returns immediately when disconnected (found during testing: otherwise each call waited ~1 s). Limitation: a reader that started before a commit may re-populate a stale entry for at most the TTL.
- **Max payment** is capped at 500,000,000 per request (overflow guard; not in the assignment).
- **Not verified:** multi-*instance* concurrency was verified with many concurrent requests against one app instance, which relies only on PostgreSQL row locks; a literal two-container run was not executed.


## 9. Frontend decisions (Phase 3)
- **Separate SPA + CORS.** The brief wants a configurable backend URL in the frontend, so the SPA is its own Vite app calling `:8080`. The API allows any origin by default (no auth/cookies); `Cors__AllowedOrigins` restricts it. In production I would serve the SPA and API behind one origin and restrict CORS.
- **HashRouter** so deep links work on any static host with no server rewrite rules.
- **Double submit protection, three layers:** a synchronous in-flight ref (state updates are async, so `disabled` alone can still allow two fast clicks), disabled buttons, and an `Idempotency-Key` per attempt that is regenerated whenever the inputs change. Reverse is protected by the ref plus the server's 409.
- **Payment method** is a required API field, so the form offers Cash (default), bKash, Nagad, Card, Bank transfer.
- **Time:** every timestamp is formatted with `timeZone: 'Asia/Dhaka'` and labelled BST; "today" and the future-time guard use Dhaka time; the optional received-at input is interpreted as Dhaka time, not the browser's.
- **Branch selection** is stored in localStorage and used for admission and payments; the student list is deliberately global (brief: "all students").
- **Errors** always render as an on-screen banner in plain language (network down, 4xx/5xx, non-JSON). An error boundary prevents a blank page.
- **Not done:** no automated browser (Playwright) tests; UI was verified via typecheck/build/unit tests and API-level flows. No authentication (per brief).
- **Connection pool cap (found by the load test):** Npgsql's default pool (100) equals PostgreSQL's default `max_connections` (100); after a burst the app held every slot and even the health check failed ("too many clients"). The app now defaults to `Maximum Pool Size=40` and a 20 s idle lifetime unless the connection string sets them, and compose raises `max_connections` to 200. With N instances keep N × pool size below `max_connections` (or put PgBouncer in front).
