import { describe, expect, it } from 'vitest';
import { dhakaLocalToIso, formatDhaka, todayInDhaka } from './datetime';

describe('Dhaka time', () => {
  it('rolls the date over at 18:00 UTC', () => {
    expect(todayInDhaka(new Date('2026-12-10T17:59:00Z'))).toBe('2026-12-10');
    expect(todayInDhaka(new Date('2026-12-10T18:00:00Z'))).toBe('2026-12-11');
  });
  it('converts a Dhaka wall-clock value to UTC', () => {
    expect(dhakaLocalToIso('2026-12-10T00:30')).toBe('2026-12-09T18:30:00.000Z');
  });
  it('formats in BST', () => {
    expect(formatDhaka('2026-12-09T18:30:00Z')).toContain('10 Dec 2026');
  });
});
