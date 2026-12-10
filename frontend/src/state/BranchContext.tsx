import { createContext, useContext, useEffect, useMemo, useState, type ReactNode } from 'react';
import { useQuery } from '@tanstack/react-query';
import { listBranches } from '../api/endpoints';
import type { Branch } from '../api/types';

interface Ctx { branches: Branch[]; branch: Branch | null; setBranchId: (id: number) => void; loading: boolean; error: unknown }
const C = createContext<Ctx>(null!);
export const useBranch = () => useContext(C);
const KEY = 'feeledger.branchId';

export function BranchProvider({ children }: { children: ReactNode }) {
  const q = useQuery({ queryKey: ['branches'], queryFn: listBranches });
  const [id, setId] = useState<number | null>(() => { const v = localStorage.getItem(KEY); return v ? Number(v) : null; });
  const branches = q.data ?? [];
  const branch = branches.find(b => b.id === id) ?? null;
  useEffect(() => { if (!branch && branches.length === 1) setId(branches[0].id); }, [branch, branches]);
  const value = useMemo<Ctx>(() => ({
    branches, branch, loading: q.isLoading, error: q.error,
    setBranchId: (n: number) => { localStorage.setItem(KEY, String(n)); setId(n); },
  }), [branches, branch, q.isLoading, q.error]);
  return <C.Provider value={value}>{children}</C.Provider>;
}
