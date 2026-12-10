import { useRef, useState, type FormEvent } from 'react';
import { Link, useParams } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { getStudent, receivePayment, reversePayment } from '../api/endpoints';
import { ApiError } from '../api/client';
import type { Payment } from '../api/types';
import { Banner, Empty, ErrorBanner, Loading, Modal, NeedBranch } from '../components/ui';
import { dhakaLocalToIso, formatDhaka, nowInDhakaLocal } from '../lib/datetime';
import { parseWholeTaka, taka } from '../lib/money';
import { newKey } from '../lib/uuid';
import { messageOf } from '../lib/errors';
import { CourseTable } from './Admission';

const METHODS: [string, string][] = [['CASH', 'Cash'], ['BKASH', 'bKash'], ['NAGAD', 'Nagad'], ['CARD', 'Card'], ['BANK_TRANSFER', 'Bank transfer']];

function PaymentForm({ studentId, branchId, branchName, due, onDone }: { studentId: number; branchId: number; branchName: string; due: number; onDone: (m: string) => void }) {
  const qc = useQueryClient();
  const [amount, setAmount] = useState('');
  const [when, setWhen] = useState('');
  const [method, setMethod] = useState('CASH');
  const key = useRef(newKey());
  const busy = useRef(false);
  const value = parseWholeTaka(amount);
  const tooMuch = value !== null && value > due;
  const future = when !== '' && when > nowInDhakaLocal();
  const valid = value !== null && value > 0 && !tooMuch && !future;
  const m = useMutation({
    mutationFn: () => receivePayment(studentId, { branchId, method, amount: value!, ...(when ? { receivedAt: dhakaLocalToIso(when) } : {}) }, key.current),
    onSuccess: r => {
      setAmount(''); setWhen(''); key.current = newKey();
      qc.invalidateQueries({ queryKey: ['student', studentId] }); qc.invalidateQueries({ queryKey: ['students'] });
      onDone(`Payment received. Receipt ${r.receiptNumber}. Remaining due ${taka(r.totalDue)}.`);
    },
    onError: () => qc.invalidateQueries({ queryKey: ['student', studentId] }),
    onSettled: () => { busy.current = false; },
  });
  const submit = (e: FormEvent) => { e.preventDefault(); if (busy.current || !valid) return; busy.current = true; m.mutate(); };
  return (
    <form className="card" onSubmit={submit}>
      <h2>Receive payment</h2>
      <p className="hint">Recorded under <strong>{branchName}</strong>. Due now: {taka(due)}.</p>
      <div className="row">
        <label>Amount (৳)<input inputMode="numeric" value={amount} onChange={e => { key.current = newKey(); setAmount(e.target.value); }} aria-invalid={amount !== '' && !valid} /></label>
        <label>Payment method
          <select value={method} onChange={e => { key.current = newKey(); setMethod(e.target.value); }}>
            {METHODS.map(([v, l]) => <option key={v} value={v}>{l}</option>)}
          </select>
        </label>
        <label>Time received (Bangladesh time, optional)
          <input type="datetime-local" value={when} max={nowInDhakaLocal()} onChange={e => { key.current = newKey(); setWhen(e.target.value); }} />
        </label>
        <button type="button" onClick={() => { key.current = newKey(); setWhen(''); }} disabled={!when}>Use current time</button>
      </div>
      {amount !== '' && value === null && <p className="hint error-text">Enter the amount in whole Taka, digits only.</p>}
      {value === 0 && <p className="hint error-text">The amount must be more than ৳ 0.</p>}
      {tooMuch && <p className="hint error-text">This is more than the due of {taka(due)}. Enter {taka(due)} or less.</p>}
      {future && <p className="hint error-text">The time received cannot be in the future.</p>}
      <ErrorBanner error={m.error} />
      <button className="primary" disabled={m.isPending || !valid || due === 0}>{m.isPending ? 'Saving…' : 'Receive payment'}</button>
      {due === 0 && <p className="hint">Nothing is due. This student has paid in full.</p>}
    </form>
  );
}

function ReverseDialog({ payment, studentId, onClose, onDone }: { payment: Payment; studentId: number; onClose: () => void; onDone: (m: string) => void }) {
  const qc = useQueryClient();
  const [reason, setReason] = useState('');
  const busy = useRef(false);
  const m = useMutation({
    mutationFn: () => reversePayment(payment.id, reason.trim()),
    onSuccess: () => onDone(`Receipt ${payment.receiptNumber} was reversed.`),
    onError: (e: unknown) => { if (e instanceof ApiError && e.status === 409) onDone(`${messageOf(e)} The list has been refreshed.`); },
    onSettled: () => { busy.current = false; qc.invalidateQueries({ queryKey: ['student', studentId] }); qc.invalidateQueries({ queryKey: ['students'] }); },
  });
  const submit = (e: FormEvent) => { e.preventDefault(); if (busy.current || !reason.trim()) return; busy.current = true; m.mutate(); };
  return (
    <Modal title={`Reverse receipt ${payment.receiptNumber}`} onClose={onClose}>
      <form onSubmit={submit}>
        <p>This cancels the payment of <strong>{taka(payment.amount)}</strong>. It stays in the history and cannot be undone.</p>
        <label>Reason for reversal (required)<textarea value={reason} onChange={e => setReason(e.target.value)} rows={3} maxLength={500} required /></label>
        <ErrorBanner error={m.error} />
        <div className="row end">
          <button type="button" onClick={onClose}>Keep payment</button>
          <button className="danger" disabled={m.isPending || !reason.trim()}>{m.isPending ? 'Reversing…' : 'Reverse payment'}</button>
        </div>
      </form>
    </Modal>
  );
}

export default function StudentDetails() {
  const id = Number(useParams().id);
  const q = useQuery({ queryKey: ['student', id], queryFn: () => getStudent(id), enabled: Number.isFinite(id) });
  const [note, setNote] = useState<string | null>(null);
  const [reversing, setReversing] = useState<Payment | null>(null);
  const s = q.data;
  return (
    <>
      <p><Link to="/students">← All students</Link></p>
      {q.isLoading && <Loading />}
      <ErrorBanner error={q.error} />
      {s && (
        <>
          <h1>{s.name}</h1>
          <p className="muted">{s.mobile} · {s.program.name} · admitted at {s.branch.name} on {formatDhaka(s.admittedAt)} · discount {s.discountPercent}%</p>
          {note && <Banner kind="success">{note}</Banner>}
          <section className="card">
            <h2>Fees</h2>
            <CourseTable p={s} />
            <div className="totals">
              <div><span>Total payable</span><strong>{taka(s.totalPayable)}</strong></div>
              <div><span>Total paid</span><strong>{taka(s.totalPaid)}</strong></div>
              <div className={s.totalDue > 0 ? 'due' : 'settled'}><span>Due</span><strong>{taka(s.totalDue)}</strong></div>
            </div>
          </section>
          <NeedBranch>{(bid, bname) => <PaymentForm studentId={s.id} branchId={bid} branchName={bname} due={s.totalDue} onDone={setNote} />}</NeedBranch>
          <section className="card">
            <h2>Payments</h2>
            {!s.payments?.length ? <Empty>No payments yet.</Empty> : (
              <div className="scroll"><table>
                <thead><tr><th>Receipt</th><th>Received</th><th>Branch</th><th className="num">Amount</th><th>Status</th><th /></tr></thead>
                <tbody>{s.payments.map(p => (
                  <tr key={p.id} className={p.status === 'reversed' ? 'struck' : ''}>
                    <td className="num">{p.receiptNumber}</td><td>{formatDhaka(p.receivedAt)}</td><td>{p.branch.name}</td><td className="num">{taka(p.amount)}</td>
                    <td>{p.reversal ? <>Reversed {formatDhaka(p.reversal.reversedAt)}<br /><span className="muted">Reason: {p.reversal.reason}</span></> : 'Active'}</td>
                    <td>{!p.reversal && <button onClick={() => { setNote(null); setReversing(p); }}>Reverse</button>}</td>
                  </tr>))}</tbody>
              </table></div>
            )}
          </section>
          {!!s.reversals?.length && (
            <section className="card">
              <h2>Reversals</h2>
              <div className="scroll"><table>
                <thead><tr><th>Receipt</th><th>Reversed</th><th>Branch</th><th className="num">Amount</th><th>Reason</th></tr></thead>
                <tbody>{s.reversals.map(r => <tr key={r.id}><td className="num">{r.receiptNumber}</td><td>{formatDhaka(r.reversedAt)}</td><td>{r.branch.name}</td><td className="num">{taka(r.amount)}</td><td>{r.reason}</td></tr>)}</tbody>
              </table></div>
            </section>
          )}
          {reversing && <ReverseDialog payment={reversing} studentId={s.id} onClose={() => setReversing(null)} onDone={m => { setNote(m); setReversing(null); }} />}
        </>
      )}
    </>
  );
}
