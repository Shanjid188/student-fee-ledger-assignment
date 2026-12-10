import { ApiError } from '../api/client';
export const messageOf = (e: unknown): string =>
  e instanceof ApiError ? e.message : 'Something unexpected went wrong. Please reload the page and try again.';
