// Load + integrity test. Usage: node load/loadtest.mjs [baseUrl] [students] [concurrency]
// Needs only Node 18+. Creates its own branch/program, so it is safe to re-run.
import { randomUUID } from 'node:crypto';
const BASE = (process.argv[2] ?? 'http://localhost:8080').replace(/\/$/, '');
const STUDENTS = Number(process.argv[3] ?? 300);
const CONC = Number(process.argv[4] ?? 100);
const post = async (p, b, h = {}) => {
  const t = performance.now();
  const r = await fetch(BASE + p, { method: 'POST', headers: { 'Content-Type': 'application/json', ...h }, body: JSON.stringify(b) });
  return { status: r.status, ms: performance.now() - t, body: await r.json().catch(() => null) };
};
const get = async p => (await fetch(BASE + p)).json();
async function pool(n, c, fn) { let i = 0; const out = []; await Promise.all(Array.from({ length: c }, async () => { while (i < n) { const k = i++; out[k] = await fn(k); } })); return out; }
const pct = (a, q) => a.slice().sort((x, y) => x - y)[Math.min(a.length - 1, Math.floor(a.length * q))].toFixed(0);
const tag = Date.now() % 1e6;

const branch = (await post('/branches', { name: `Load ${tag}` })).body;
const program = (await post('/programs', { name: `Load program ${tag}`, courses: [{ name: 'A', fee: 1000 }, { name: 'B', fee: 2000 }] })).body;
const cids = program.courses.map(c => c.id);
console.log(`branch ${branch.id} (${branch.code}), program ${program.id}; ${STUDENTS} students, concurrency ${CONC}`);

const adm = await pool(STUDENTS, CONC, k => post('/students', { name: `Load Student ${k}`, mobile: `0170${String(1000000 + k)}`, branchId: branch.id, programId: program.id, courseIds: cids, discountPercent: 10 }, { 'Idempotency-Key': randomUUID() }));
const ids = adm.filter(a => a.status === 201).map(a => a.body.id);
console.log(`admitted ${ids.length}/${STUDENTS}`);

// Phase 1: independent students, 3 installments each, all in flight together.
const t0 = performance.now();
const pays = await pool(ids.length * 3, CONC, k => post(`/students/${ids[k % ids.length]}/payments`, { branchId: branch.id, amount: 900, method: 'CASH' }, { 'Idempotency-Key': randomUUID() }));
const secs = (performance.now() - t0) / 1000;
const ok = pays.filter(p => p.status === 201);
console.log(`phase 1: ${pays.length} payments in ${secs.toFixed(1)}s = ${(pays.length / secs).toFixed(0)} req/s; 201=${ok.length}; other=${pays.length - ok.length}; p50 ${pct(pays.map(p => p.ms), .5)}ms p95 ${pct(pays.map(p => p.ms), .95)}ms p99 ${pct(pays.map(p => p.ms), .99)}ms`);

// Phase 2: one student (payable 2700, paid 0), 60 cashiers each try 100 -> exactly 27 may succeed, never more than the due.
const hot = (await post('/students', { name: 'Hot student', mobile: '01999999999', branchId: branch.id, programId: program.id, courseIds: cids, discountPercent: 10 })).body;
const hotRes = await pool(60, 60, () => post(`/students/${hot.id}/payments`, { branchId: branch.id, amount: 100, method: 'CASH' }, { 'Idempotency-Key': randomUUID() }));
const hotOk = hotRes.filter(r => r.status === 201).length, hot422 = hotRes.filter(r => r.status === 422).length;
const hotFinal = await get(`/students/${hot.id}`);
console.log(`phase 2 (60 cashiers, one student, due ${hot.totalPayable}): 201=${hotOk} 422=${hot422} final due=${hotFinal.totalDue}`);

// Audit: receipt numbers for this branch must be exactly 1..N with no gap or duplicate.
const day = new Date(Date.now() + 6 * 3600e3).toISOString().slice(0, 10);
const rep = await get(`/branches/${branch.id}/collections?date=${day}`);
const nums = rep.payments.map(p => Number(p.receiptNumber.slice(3))).sort((a, b) => a - b);
const gapless = nums.every((n, i) => n === i + 1);
console.log(`audit: ${nums.length} receipts, branch prefix ${rep.payments[0]?.receiptNumber.slice(0, 3)}, sequence 1..${nums.at(-1)} gapless+unique = ${gapless}`);
const bad = [];
if (!gapless) bad.push('receipt sequence broken');
if (hotFinal.totalDue < 0 || hotOk !== 27) bad.push('overpayment guard failed');
if (rep.summary.paymentCount !== ok.length + hotOk) bad.push('report count mismatch');
console.log(bad.length ? 'FAIL: ' + bad.join('; ') : 'PASS: all integrity checks held');
process.exit(bad.length ? 1 : 0);
