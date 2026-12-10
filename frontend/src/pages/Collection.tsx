import { useState } from 'react';
import { Link } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import { getCollection } from '../api/endpoints';
import { Empty, ErrorBanner, Loading, NeedBranch } from '../components/ui';
import { formatDhaka, todayInDhaka } from '../lib/datetime';
import { taka } from '../lib/money';

function Report({ branchId, name }: { branchId: number; name: string }) {
  const [date, setDate] = useState(todayInDhaka());
  const q = useQuery({ queryKey: ['collection', branchId, date], queryFn: () => getCollection(branchId, date), enabled: !!date });
  const r = q.data;
  return (
    <>
      <div className="row">
        <label>Date (Bangladesh)<input type="date" value={date} max={todayInDhaka()} onChange={e => setDate(e.target.value)} /></label>
        <button onClick={() => q.refetch()} disabled={q.isFetching}>{q.isFetching ? 'Refreshing…' : 'Refresh'}</button>
      </div>
      <p className="hint">Report for <strong>{name}</strong>. A day runs from 12:00 am to 11:59 pm Bangladesh time.</p>
      {!date && <p className="hint error-text">Choose a date.</p>}
      {q.isLoading && <Loading />}
      <ErrorBanner error={q.error} />
      {r && (
        <>
          <div className="totals">
            <div><span>Collected ({r.summary.paymentCount})</span><strong>{taka(r.summary.grossCollected)}</strong></div>
            <div><span>Reversed ({r.summary.reversalCount})</span><strong>{taka(r.summary.reversedAmount)}</strong></div>
            <div className="settled"><span>Net cash to reconcile</span><strong>{taka(r.summary.netCollection)}</strong></div>
          </div>
          {r.summary.byMethod.length > 0 && <p className="muted">By method: {r.summary.byMethod.map(m => `${m.method} ${taka(m.amount)} (${m.count})`).join(', ')}</p>}
          <section className="card"><h2>Payments received</h2>
            {r.payments.length === 0 ? <Empty>No payments were received on this day.</Empty> : (
              <div className="scroll"><table><thead><tr><th>Receipt</th><th>Time</th><th>Student</th><th className="num">Amount</th></tr></thead>
                <tbody>{r.payments.map(p => <tr key={p.paymentId}><td className="num">{p.receiptNumber}</td><td>{formatDhaka(p.receivedAt)}</td><td><Link to={`/students/${p.studentId}`}>{p.studentName}</Link></td><td className="num">{taka(p.amount)}</td></tr>)}</tbody></table></div>
            )}
          </section>
          <section className="card"><h2>Reversals made</h2>
            {r.reversals.length === 0 ? <Empty>No payments were reversed on this day.</Empty> : (
              <div className="scroll"><table><thead><tr><th>Receipt</th><th>Reversed at</th><th>Student</th><th className="num">Amount</th><th>Reason</th></tr></thead>
                <tbody>{r.reversals.map(p => <tr key={p.reversalId}><td className="num">{p.receiptNumber}</td><td>{formatDhaka(p.reversedAt)}<br /><span className="muted">paid {formatDhaka(p.originalReceivedAt)}</span></td><td><Link to={`/students/${p.studentId}`}>{p.studentName}</Link></td><td className="num">−{taka(p.amount)}</td><td>{p.reason}</td></tr>)}</tbody></table></div>
            )}
          </section>
        </>
      )}
    </>
  );
}

export default function Collection() {
  return <><h1>Daily collection</h1><NeedBranch>{(id, name) => <Report key={id} branchId={id} name={name} />}</NeedBranch></>;
}
