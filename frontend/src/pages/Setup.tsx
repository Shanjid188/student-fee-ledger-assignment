import { useRef, useState, type FormEvent } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { createBranch, createProgram, listPrograms, updateCourseFee } from '../api/endpoints';
import type { Course } from '../api/types';
import { Banner, Empty, ErrorBanner, Loading } from '../components/ui';
import { parseWholeTaka, taka } from '../lib/money';
import { useBranch } from '../state/BranchContext';

function BranchForm() {
  const qc = useQueryClient();
  const { branches, setBranchId } = useBranch();
  const [name, setName] = useState('');
  const busy = useRef(false);
  const m = useMutation({
    mutationFn: () => createBranch(name.trim()),
    onSuccess: b => { setName(''); qc.invalidateQueries({ queryKey: ['branches'] }); if (branches.length === 0) setBranchId(b.id); },
    onSettled: () => { busy.current = false; },
  });
  const submit = (e: FormEvent) => { e.preventDefault(); if (busy.current || !name.trim()) return; busy.current = true; m.mutate(); };
  return (
    <section className="card">
      <h2>Branches</h2>
      <form onSubmit={submit} className="row">
        <label>New branch name<input value={name} onChange={e => setName(e.target.value)} maxLength={100} required /></label>
        <button className="primary" disabled={m.isPending || !name.trim()}>{m.isPending ? 'Creating…' : 'Create branch'}</button>
      </form>
      <ErrorBanner error={m.error} />
      {m.isSuccess && <Banner kind="success">Branch created. Its receipt series starts at 1.</Banner>}
      {branches.length === 0 ? <Empty>No branches yet. Create the first one above.</Empty> : (
        <table><thead><tr><th>Name</th><th>Code</th></tr></thead>
          <tbody>{branches.map(b => <tr key={b.id}><td>{b.name}</td><td className="num">{b.code}</td></tr>)}</tbody></table>
      )}
    </section>
  );
}

function ProgramForm() {
  const qc = useQueryClient();
  const [name, setName] = useState('');
  const [rows, setRows] = useState([{ name: '', fee: '' }]);
  const busy = useRef(false);
  const parsed = rows.map(r => ({ name: r.name.trim(), fee: parseWholeTaka(r.fee) }));
  const valid = name.trim() !== '' && parsed.length > 0 && parsed.every(r => r.name && r.fee !== null);
  const m = useMutation({
    mutationFn: () => createProgram(name.trim(), parsed.map(r => ({ name: r.name, fee: r.fee! }))),
    onSuccess: () => { setName(''); setRows([{ name: '', fee: '' }]); qc.invalidateQueries({ queryKey: ['programs'] }); },
    onSettled: () => { busy.current = false; },
  });
  const submit = (e: FormEvent) => { e.preventDefault(); if (busy.current || !valid) return; busy.current = true; m.mutate(); };
  const set = (i: number, k: 'name' | 'fee', v: string) => setRows(rows.map((r, j) => (j === i ? { ...r, [k]: v } : r)));
  return (
    <section className="card">
      <h2>New program</h2>
      <form onSubmit={submit}>
        <label>Program name<input value={name} onChange={e => setName(e.target.value)} placeholder="Web Development - Spring 2027 Batch" required /></label>
        <fieldset>
          <legend>Courses and fees (whole Taka)</legend>
          {rows.map((r, i) => (
            <div className="row" key={i}>
              <label>Course name<input value={r.name} onChange={e => set(i, 'name', e.target.value)} /></label>
              <label>Fee (৳)<input inputMode="numeric" value={r.fee} onChange={e => set(i, 'fee', e.target.value)} /></label>
              <button type="button" disabled={rows.length === 1} onClick={() => setRows(rows.filter((_, j) => j !== i))}>Remove</button>
            </div>
          ))}
          <button type="button" onClick={() => setRows([...rows, { name: '', fee: '' }])}>Add another course</button>
        </fieldset>
        {!valid && (name || rows.some(r => r.name || r.fee)) && <p className="hint">Every course needs a name and a fee in whole Taka (digits only).</p>}
        <button className="primary" disabled={m.isPending || !valid}>{m.isPending ? 'Saving…' : 'Create program'}</button>
      </form>
      <ErrorBanner error={m.error} />
      {m.isSuccess && <Banner kind="success">Program created.</Banner>}
    </section>
  );
}

function FeeRow({ c }: { c: Course }) {
  const qc = useQueryClient();
  const [v, setV] = useState(String(c.fee));
  const busy = useRef(false);
  const fee = parseWholeTaka(v);
  const m = useMutation({
    mutationFn: () => updateCourseFee(c.id, fee!),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['programs'] }),
    onSettled: () => { busy.current = false; },
  });
  return (
    <tr>
      <td>{c.name}</td><td className="num">{taka(c.fee)}</td>
      <td>
        <form className="row tight" onSubmit={e => { e.preventDefault(); if (busy.current || fee === null || fee === c.fee) return; busy.current = true; m.mutate(); }}>
          <input aria-label={`New fee for ${c.name}`} inputMode="numeric" value={v} onChange={e => setV(e.target.value)} />
          <button disabled={m.isPending || fee === null || fee === c.fee}>Save fee</button>
        </form>
        {fee === null && <span className="hint">Whole Taka, digits only.</span>}
        <ErrorBanner error={m.error} />
      </td>
    </tr>
  );
}

function Programs() {
  const q = useQuery({ queryKey: ['programs'], queryFn: listPrograms });
  return (
    <section className="card">
      <h2>Programs and course fees</h2>
      <p className="hint">Changing a fee affects only students admitted afterwards. Existing students keep the fee they were admitted at.</p>
      {q.isLoading && <Loading />}
      <ErrorBanner error={q.error} />
      {q.data?.length === 0 && <Empty>No programs yet. Create one above.</Empty>}
      {q.data?.map(p => (
        <div key={p.id}>
          <h3>{p.name}</h3>
          <table><thead><tr><th>Course</th><th className="num">Current fee</th><th>Change fee</th></tr></thead>
            <tbody>{p.courses.map(c => <FeeRow key={c.id + ':' + c.fee} c={c} />)}</tbody></table>
        </div>
      ))}
    </section>
  );
}

export default function Setup() {
  return <><h1>Setup</h1><BranchForm /><ProgramForm /><Programs /></>;
}
