import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { listStudents } from '../api/endpoints';
import { Empty, ErrorBanner, Loading } from '../components/ui';
import { taka } from '../lib/money';

const SIZE = 25;
export default function Students() {
  const [text, setText] = useState('');
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  useEffect(() => { const t = setTimeout(() => { setSearch(text); setPage(1); }, 300); return () => clearTimeout(t); }, [text]);
  const q = useQuery({ queryKey: ['students', search, page], queryFn: () => listStudents(search, page, SIZE), placeholderData: keepPreviousData });
  const pages = q.data ? Math.max(1, Math.ceil(q.data.totalCount / SIZE)) : 1;
  return (
    <>
      <h1>Students</h1>
      <label>Search by name or mobile<input type="search" value={text} onChange={e => setText(e.target.value)} placeholder="e.g. Rahim or 01712" /></label>
      {q.isLoading && <Loading />}
      <ErrorBanner error={q.error} />
      {q.data && (q.data.items.length === 0
        ? <Empty>{search ? `No student matches “${search}”.` : 'No students admitted yet. Use Admission to add the first one.'}</Empty>
        : (
          <div className="scroll">
            <table>
              <thead><tr><th>Name</th><th>Mobile</th><th>Program</th><th>Branch</th><th className="num">Total payable</th><th className="num">Total paid</th><th className="num">Due</th></tr></thead>
              <tbody>{q.data.items.map(s => (
                <tr key={s.id}>
                  <td><Link to={`/students/${s.id}`}>{s.name}</Link></td><td>{s.mobile}</td><td>{s.program.name}</td><td>{s.branch.name}</td>
                  <td className="num">{taka(s.totalPayable)}</td><td className="num">{taka(s.totalPaid)}</td>
                  <td className={'num ' + (s.totalDue > 0 ? 'due' : 'settled')}>{s.totalDue > 0 ? taka(s.totalDue) : 'Paid in full'}</td>
                </tr>))}
              </tbody>
            </table>
          </div>
        ))}
      {q.data && q.data.totalCount > SIZE && (
        <div className="row pager">
          <button disabled={page <= 1} onClick={() => setPage(page - 1)}>Previous</button>
          <span>Page {page} of {pages} ({q.data.totalCount} students)</span>
          <button disabled={page >= pages} onClick={() => setPage(page + 1)}>Next</button>
        </div>
      )}
    </>
  );
}
