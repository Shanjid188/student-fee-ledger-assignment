import { useQuery } from '@tanstack/react-query';
import { getDueReport } from '../api/endpoints';
import { Empty, ErrorBanner, Loading, NeedBranch } from '../components/ui';
import { formatDhaka } from '../lib/datetime';
import { taka } from '../lib/money';

function Report({ branchId, name }: { branchId: number; name: string }) {
  const q = useQuery({ queryKey: ['due', branchId], queryFn: () => getDueReport(branchId) });
  const r = q.data;
  return (
    <>
      <p className="hint">Students admitted at <strong>{name}</strong>, grouped by program.</p>
      {q.isLoading && <Loading />}
      <ErrorBanner error={q.error} />
      {r && (r.programs.length === 0 ? <Empty>No students have been admitted at this branch yet.</Empty> : (
        <div className="scroll"><table>
          <thead><tr><th>Program</th><th className="num">Students</th><th className="num">Payable</th><th className="num">Paid</th><th className="num">Due</th></tr></thead>
          <tbody>{r.programs.map(p => <tr key={p.programId}><td>{p.programName}</td><td className="num">{p.studentCount}</td><td className="num">{taka(p.totalPayable)}</td><td className="num">{taka(p.totalPaid)}</td><td className="num due">{taka(p.totalDue)}</td></tr>)}</tbody>
          <tfoot><tr><th>All programs</th><th className="num">{r.grandTotal.studentCount}</th><th className="num">{taka(r.grandTotal.totalPayable)}</th><th className="num">{taka(r.grandTotal.totalPaid)}</th><th className="num">{taka(r.grandTotal.totalDue)}</th></tr></tfoot>
        </table></div>
      ))}
      {r && <p className="muted">Generated {formatDhaka(r.generatedAt)}</p>}
    </>
  );
}
export default function DueReportPage() {
  return <><h1>Branch dues</h1><NeedBranch>{(id, name) => <Report key={id} branchId={id} name={name} />}</NeedBranch></>;
}
