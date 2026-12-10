import { api } from './client';
import type * as T from './types';

export const listBranches = () => api<T.Branch[]>('GET', '/branches');
export const createBranch = (name: string) => api<T.Branch>('POST', '/branches', { name });
export const listPrograms = () => api<T.Program[]>('GET', '/programs');
export const createProgram = (name: string, courses: { name: string; fee: number }[]) =>
  api<T.Program>('POST', '/programs', { name, courses });
export const updateCourseFee = (id: number, fee: number) => api<unknown>('PATCH', `/courses/${id}`, { fee });

export const previewAdmission = (i: Omit<T.AdmitInput, 'name' | 'mobile'> & { name?: string; mobile?: string }) =>
  api<T.Preview>('POST', '/students/preview', i);
export const admit = (i: T.AdmitInput, key: string) =>
  api<T.StudentDetail>('POST', '/students', i, { 'Idempotency-Key': key });
export const listStudents = (search: string, page: number, pageSize: number) => {
  const q = new URLSearchParams({ page: String(page), pageSize: String(pageSize) });
  if (search.trim()) q.set('search', search.trim());
  return api<T.Paged<T.StudentListItem>>('GET', `/students?${q}`);
};
export const getStudent = (id: number) => api<T.StudentDetail>('GET', `/students/${id}`);
export const receivePayment = (id: number, body: { branchId: number; amount: number; method: string; receivedAt?: string }, key: string) =>
  api<{ receiptNumber: string; totalDue: number }>('POST', `/students/${id}/payments`, body, { 'Idempotency-Key': key });
export const reversePayment = (id: number, reason: string) =>
  api<{ receiptNumber: string }>('POST', `/payments/${id}/reversal`, { reason });
export const getCollection = (branchId: number, date: string) =>
  api<T.CollectionReport>('GET', `/branches/${branchId}/collections?date=${date}`);
export const getDueReport = (branchId: number) => api<T.DueReport>('GET', `/branches/${branchId}/due-report`);
