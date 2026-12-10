import { useEffect, useMemo, useRef, useState, type FormEvent } from 'react';
import { Link } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { admit, listPrograms, previewAdmission } from '../api/endpoints';
import type { Preview, StudentDetail } from '../api/types';
import { Banner, ErrorBanner, Loading, NeedBranch } from '../components/ui';
import { taka } from '../lib/money';
import { newKey } from '../lib/uuid';

export function CourseTable({ p }: { p: Preview }) {
  return (
    <table>
      <thead><tr><th>Course</th><th className="num">Fee</th><th className="num">Discount</th><th className="num">Payable</th></tr></thead>
      <tbody>{p.courses.map(c => <tr key={c.courseId}><td>{c.name}</td><td className="num">{taka(c.fee)}</td><td className="num">{taka(c.discountAmount)}</td><td className="num">{taka(c.payableAmount)}</td></tr>)}</tbody>
      <tfoot><tr><th>Total</th><th className="num">{taka(p.totalFee)}</th><th className="num">{taka(p.totalDiscount)}</th><th className="num">{taka(p.totalPayable)}</th></tr></tfoot>
    </table>
  );
}

const DISCOUNT_RE = /^(\d{1,3})(\.\d{1,2})?$/;

function Form({ branchId, branchName }: { branchId: number; branchName: string }) {
  const qc = useQueryClient();
  const programs = useQuery({ queryKey: ['programs'], queryFn: listPrograms });
  const [name, setName] = useState('');
  const [mobile, setMobile] = useState('');
  const [programId, setProgramId] = useState<number | ''>('');
  const [courseIds, setCourseIds] = useState<number[]>([]);
  const [discount, setDiscount] = useState('0');
  const [done, setDone] = useState<StudentDetail | null>(null);
  const key = useRef(newKey());
  const busy = useRef(false);
  const touch = () => { key.current = newKey(); };

  const program = programs.data?.find(p => p.id === programId);
  const discountOk = DISCOUNT_RE.test(discount) && Number(discount) <= 100;
  const ready = programId !== '' && courseIds.length > 0 && discountOk;
  const sortedIds = useMemo(() => [...courseIds].sort((a, b) => a - b), [courseIds]);

  const [debounced, setDebounced] = useState({ programId, sortedIds, discount });
  useEffect(() => { const t = setTimeout(() => setDebounced({ programId, sortedIds, discount }), 250); return () => clearTimeout(t); }, [programId, sortedIds, discount]);
  const preview = useQuery({
    queryKey: ['preview', branchId, debounced.programId, debounced.sortedIds, debounced.discount],
    queryFn: () => previewAdmission({ branchId, programId: debounced.programId as number, courseIds: debounced.sortedIds, discountPercent: Number(debounced.discount) }),
    enabled: ready && debounced.programId === programId && debounced.discount === discount,
    retry: false,
  });

  const m = useMutation({
    mutationFn: () => admit({ name: name.trim(), mobile: mobile.trim(), branchId, programId: programId as number, courseIds: sortedIds, discountPercent: Number(discount) }, key.current),
    onSuccess: s => {
      setDone(s); setName(''); setMobile(''); setProgramId(''); setCourseIds([]); setDiscount('0'); touch();
      qc.invalidateQueries({ queryKey: ['students'] });
    },
    onSettled: () => { busy.current = false; },
  });
  const submit = (e: FormEvent) => {
    e.preventDefault();
    if (busy.current || !ready || !name.trim() || !mobile.trim()) return;
    busy.current = true; setDone(null); m.mutate();
  };
  const toggle = (id: number) => { touch(); setCourseIds(c => (c.includes(id) ? c.filter(x => x !== id) : [...c, id])); };

  return (
    <>
      <p className="hint">Admitting at <strong>{branchName}</strong>.</p>
      {done && (
        <Banner kind="success">
          <strong>{done.name} is admitted.</strong> Total payable {taka(done.totalPayable)}.{' '}
          <Link to={`/students/${done.id}`}>Open account to receive payment</Link>
        </Banner>
      )}
      {done && <section className="card"><h2>Fee summary for {done.name}</h2><CourseTable p={done} /></section>}
      <form className="card" onSubmit={submit}>
        <div className="row">
          <label>Student name<input value={name} onChange={e => { touch(); setName(e.target.value); }} maxLength={150} required /></label>
          <label>Mobile number<input value={mobile} inputMode="tel" onChange={e => { touch(); setMobile(e.target.value); }} placeholder="01XXXXXXXXX" required /></label>
        </div>
        <label>Program
          <select value={programId} onChange={e => { touch(); setProgramId(e.target.value ? Number(e.target.value) : ''); setCourseIds([]); }} required>
            <option value="">Select a program</option>
            {programs.data?.map(p => <option key={p.id} value={p.id}>{p.name}</option>)}
          </select>
        </label>
        {programs.isLoading && <Loading what="Loading programs" />}
        <ErrorBanner error={programs.error} />
        {programs.data?.length === 0 && <Banner kind="info">No programs exist yet. <Link to="/setup">Create one in Setup.</Link></Banner>}
        {program && (
          <fieldset>
            <legend>Courses (choose one or more)</legend>
            {program.courses.map(c => (
              <label className="check" key={c.id}>
                <input type="checkbox" checked={courseIds.includes(c.id)} onChange={() => toggle(c.id)} /> {c.name} <span className="muted">{taka(c.fee)}</span>
              </label>
            ))}
          </fieldset>
        )}
        <label>Discount %
          <input value={discount} inputMode="decimal" onChange={e => { touch(); setDiscount(e.target.value); }} aria-invalid={!discountOk} />
        </label>
        {!discountOk && <p className="hint error-text">Enter a discount from 0 to 100 with at most 2 decimal places.</p>}
        {ready && preview.isLoading && <Loading what="Calculating fees" />}
        <ErrorBanner error={preview.error} />
        {ready && preview.data && <div><h3>Fee preview</h3><CourseTable p={preview.data} /></div>}
        <ErrorBanner error={m.error} />
        <button className="primary" disabled={m.isPending || !ready || !name.trim() || !mobile.trim()}>{m.isPending ? 'Saving…' : 'Admit student'}</button>
      </form>
    </>
  );
}

export default function Admission() {
  return <><h1>Admission</h1><NeedBranch>{(id, name) => <Form branchId={id} branchName={name} />}</NeedBranch></>;
}
