const TZ = 'Asia/Dhaka';
const dt = new Intl.DateTimeFormat('en-GB', { timeZone: TZ, day: '2-digit', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit', hour12: true });
const parts = new Intl.DateTimeFormat('en-CA', { timeZone: TZ, year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', hourCycle: 'h23' });

/** "10 Dec 2026, 03:45 pm" in Bangladesh time regardless of the computer's zone. */
export const formatDhaka = (iso: string) => dt.format(new Date(iso)) + ' BST';

function dhakaParts(d: Date) {
  const o: Record<string, string> = {};
  for (const p of parts.formatToParts(d)) o[p.type] = p.value;
  return o;
}
/** Today's date in Dhaka as YYYY-MM-DD (not the browser's local date). */
export const todayInDhaka = (now = new Date()) => { const p = dhakaParts(now); return `${p.year}-${p.month}-${p.day}`; };
/** Current Dhaka wall-clock as the value of a datetime-local input. */
export const nowInDhakaLocal = (now = new Date()) => { const p = dhakaParts(now); return `${p.year}-${p.month}-${p.day}T${p.hour}:${p.minute}`; };
/** Interprets a datetime-local value as Dhaka time (UTC+6, no DST) and returns a UTC ISO string. */
export const dhakaLocalToIso = (local: string) => new Date(`${local}:00+06:00`).toISOString();
