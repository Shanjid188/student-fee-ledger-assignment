export const API_BASE: string = ((import.meta.env.VITE_API_BASE_URL as string | undefined) ?? 'http://localhost:8080').replace(/\/+$/, '');

export interface FieldError { field: string; message: string }

/** Every failure (HTTP error, network down, non-JSON reply) becomes an ApiError with a user-readable message. */
export class ApiError extends Error {
  constructor(message: string, public status: number, public code: string, public fields: FieldError[] = []) {
    super(message);
  }
}

const FIELD_LABELS: Record<string, string> = {
  name: 'Name', mobile: 'Mobile', discountPercent: 'Discount %', amount: 'Amount', receivedAt: 'Time received',
  reason: 'Reason', fee: 'Fee', method: 'Payment method', courseIds: 'Courses', programId: 'Program', branchId: 'Branch',
};

function friendlyFields(fields: FieldError[]): string {
  return fields.map(f => `${FIELD_LABELS[f.field.split(/[.[]/)[0]] ?? f.field}: ${f.message}`).join(' ');
}

export async function api<T>(method: string, path: string, body?: unknown, headers: Record<string, string> = {}): Promise<T> {
  let res: Response;
  try {
    res = await fetch(API_BASE + path, {
      method,
      headers: { ...(body !== undefined ? { 'Content-Type': 'application/json' } : {}), ...headers },
      body: body !== undefined ? JSON.stringify(body) : undefined,
    });
  } catch {
    throw new ApiError('Cannot reach the server. Check your internet connection or that the backend is running, then try again.', 0, 'NETWORK');
  }
  const text = await res.text();
  let json: any = null;
  try { json = text ? JSON.parse(text) : null; } catch { /* non-JSON body */ }
  if (res.ok) return json as T;
  const fields: FieldError[] = Array.isArray(json?.errors) ? json.errors : [];
  const base: string | undefined = json?.detail;
  let message = base ?? `The server returned an unexpected error (${res.status}). Please try again.`;
  if (fields.length) message = friendlyFields(fields);
  if (res.status >= 500 && !base) message = 'Something went wrong on the server. Please try again in a moment.';
  throw new ApiError(message, res.status, json?.code ?? `HTTP_${res.status}`, fields);
}
