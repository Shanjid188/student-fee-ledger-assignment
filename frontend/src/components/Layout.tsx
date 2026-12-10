import { NavLink, Outlet } from 'react-router-dom';
import { useBranch } from '../state/BranchContext';
import { ErrorBoundary } from './ui';

const links: [string, string][] = [
  ['/students', 'Students'], ['/admission', 'Admission'], ['/collection', 'Daily collection'], ['/due', 'Branch dues'], ['/setup', 'Setup'],
];

export default function Layout() {
  const { branches, branch, setBranchId } = useBranch();
  return (
    <>
      <header className="top">
        <strong className="brand">Fee Ledger</strong>
        <nav aria-label="Main">{links.map(([to, label]) => <NavLink key={to} to={to}>{label}</NavLink>)}</nav>
        <label className="branch">
          Branch
          <select value={branch?.id ?? ''} onChange={e => setBranchId(Number(e.target.value))} aria-label="Your branch">
            <option value="" disabled>Select your branch</option>
            {branches.map(b => <option key={b.id} value={b.id}>{b.name}</option>)}
          </select>
        </label>
      </header>
      <main><ErrorBoundary><Outlet /></ErrorBoundary></main>
    </>
  );
}
