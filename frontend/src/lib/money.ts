const nf = new Intl.NumberFormat('en-BD');
export const taka = (n: number) => `৳ ${nf.format(n)}`;
/** Parses a whole-Taka input. Returns null for anything that is not a positive-or-zero integer. */
export const parseWholeTaka = (s: string): number | null => (/^\d{1,12}$/.test(s.trim()) ? Number(s.trim()) : null);
