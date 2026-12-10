import { Component, useEffect, useRef, type ErrorInfo, type ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { messageOf } from '../lib/errors';
import { useBranch } from '../state/BranchContext';

export const Banner = ({ kind = 'error', children }: { kind?: 'error' | 'success' | 'info'; children: ReactNode }) => (
  <div className={`banner ${kind}`} role={kind === 'error' ? 'alert' : 'status'}>{children}</div>
);
export const ErrorBanner = ({ error }: { error: unknown }) => (error ? <Banner>{messageOf(error)}</Banner> : null);
export const Loading = ({ what = 'Loading' }: { what?: string }) => <p className="muted" role="status">{what}…</p>;
export const Empty = ({ children }: { children: ReactNode }) => <p className="empty">{children}</p>;

/** Cashiers must choose a branch before anything is recorded under it. */
export function NeedBranch({ children }: { children: (id: number, name: string) => ReactNode }) {
  const { branch, branches, loading, error } = useBranch();
  if (loading) return <Loading what="Loading branches" />;
  if (error) return <ErrorBanner error={error} />;
  if (!branch) return (
    <Banner kind="info">
      {branches.length === 0
        ? <>No branches exist yet. <Link to="/setup">Create the first branch in Setup.</Link></>
        : 'Choose your branch from the menu at the top of the page to continue.'}
    </Banner>
  );
  return <>{children(branch.id, branch.name)}</>;
}

export class ErrorBoundary extends Component<{ children: ReactNode }, { failed: boolean }> {
  state = { failed: false };
  static getDerivedStateFromError() { return { failed: true }; }
  componentDidCatch(e: Error, i: ErrorInfo) { console.error(e, i); }
  render() {
    if (!this.state.failed) return this.props.children;
    return (
      <div className="banner error" role="alert">
        <strong>This page hit a problem.</strong> Nothing was lost on the server. <button onClick={() => location.reload()}>Reload the page</button>
      </div>
    );
  }
}

export function Modal({ title, onClose, children }: { title: string; onClose: () => void; children: ReactNode }) {
  const ref = useRef<HTMLDivElement>(null);
  useEffect(() => {
    const prev = document.activeElement as HTMLElement | null;
    ref.current?.querySelector<HTMLElement>('textarea,input,button')?.focus();
    const onKey = (e: KeyboardEvent) => e.key === 'Escape' && onClose();
    document.addEventListener('keydown', onKey);
    return () => { document.removeEventListener('keydown', onKey); prev?.focus(); };
  }, [onClose]);
  return (
    <div className="overlay" onMouseDown={e => e.target === e.currentTarget && onClose()}>
      <div className="modal" role="dialog" aria-modal="true" aria-label={title} ref={ref}>
        <h2>{title}</h2>
        {children}
      </div>
    </div>
  );
}
