import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { LOCK_TIMEOUT_MS, LockRequests, lockBatteryLow, lockCommand, lockIcon, lockStateLabel, lockSummary, locksTone, lockTone, unlockCommand, type LockOp } from './locks';

const l = (state: string, name = 'Front Door', online = true) => ({ name, state, online });

describe('lock words', () => {
  it('labels every state', () => {
    const want: Record<string, string> = { locked: 'Locked', unlocked: 'Unlocked', locking: 'Locking…', unlocking: 'Unlocking…', open: 'Open', opening: 'Opening…', jammed: 'Jammed', unknown: 'Unknown', odd: 'Unknown' };
    for (const [s, w] of Object.entries(want)) expect(lockStateLabel(l(s))).toBe(w);
    expect(lockStateLabel(l('locked', 'x', false))).toBe('Offline');
  });
  it('gives a tone, and a different shape for locked, unlocked and jammed', () => {
    expect(lockTone(l('locked'))).toBe('ok');
    for (const s of ['unlocked', 'open', 'opening', 'locking', 'unlocking']) expect(lockTone(l(s))).toBe('warn');
    expect(lockTone(l('jammed'))).toBe('bad');
    expect(lockTone(l('unknown'))).toBe('muted');
    expect(lockTone(l('locked', 'x', false))).toBe('muted');
    expect(new Set(['locked', 'unlocked', 'jammed', 'unknown'].map((s) => lockIcon(l(s)))).size).toBe(4);
  });
  it('knows a low battery', () => {
    expect(lockBatteryLow({ battery: 20 })).toBe(true);
    expect(lockBatteryLow({ battery: 0 })).toBe(true);
    expect(lockBatteryLow({ battery: 21 })).toBe(false);
    expect(lockBatteryLow({ battery: null })).toBe(false);
  });
});

describe('lockSummary', () => {
  it('is empty without locks', () => expect(lockSummary([])).toBe(''));
  it('says what is wrong, worst first', () => {
    expect(lockSummary([l('locked'), l('locked', 'Back Door')])).toBe('All locked');
    expect(lockSummary([l('unlocked'), l('locked', 'Back Door')])).toBe('Front Door unlocked');
    expect(lockSummary([l('unlocked'), l('open', 'Back Door')])).toBe('2 doors unlocked');
    expect(lockSummary([l('locked'), l('jammed', 'Back Door')])).toBe('Back Door jammed');
    expect(lockSummary([l('unlocked'), l('jammed', 'Back Door')])).toBe('Back Door jammed · Front Door unlocked');
  });
  it('never says all locked when a lock has not confirmed it', () => {
    expect(lockSummary([l('locked', 'A'), l('locked', 'Back Door', false)])).toBe('Back Door unavailable');
    expect(lockSummary([l('locking')])).toBe('Front Door locking');
    expect(lockSummary([l('unknown')])).toBe('Front Door unavailable');
  });
  it('has the worst tone', () => {
    expect(locksTone([l('locked')])).toBe('ok');
    expect(locksTone([l('locked'), l('unlocked'), l('locked', 'x', false)])).toBe('warn');
    expect(locksTone([l('unlocked'), l('jammed')])).toBe('bad');
  });
});

describe('lock commands', () => {
  it('carry code and pin only when given', () => {
    expect(lockCommand(9)).toEqual({ cmd: 'lock.lock', id: 9 });
    expect(lockCommand(9, '12', 'r')).toEqual({ cmd: 'lock.lock', id: 9, code: '12', reqId: 'r' });
    expect(unlockCommand(9, '', '')).toEqual({ cmd: 'lock.unlock', id: 9, confirm: true });
    expect(unlockCommand(9, '12', '34', 'r')).toEqual({ cmd: 'lock.unlock', id: 9, confirm: true, code: '12', pin: '34', reqId: 'r' });
  });
});

describe('LockRequests', () => {
  let seen: (LockOp | null)[]; let r: LockRequests;
  beforeEach(() => { vi.useFakeTimers(); seen = []; r = new LockRequests((_, op) => seen.push(op)); });
  afterEach(() => vi.useRealTimers());
  const last = () => seen[seen.length - 1];

  it('waits through the transition and ends on the wanted state', () => {
    r.begin('a', 1, 'unlock', 'locked');
    expect(last()).toMatchObject({ phase: 'pending', action: 'unlock' });
    r.onState(1, 'locked'); r.onState(1, 'unlocking'); r.onState(2, 'unlocked');
    expect(seen).toHaveLength(1);
    r.onState(1, 'unlocked');
    expect(last()).toBeNull();
    vi.advanceTimersByTime(LOCK_TIMEOUT_MS * 2);
    expect(seen).toHaveLength(2);
  });
  it('fails after 10 seconds without a confirmation', () => {
    r.begin('a', 1, 'lock', 'unlocked');
    vi.advanceTimersByTime(9999); expect(last()).toMatchObject({ phase: 'pending' });
    vi.advanceTimersByTime(1); expect(last()).toMatchObject({ phase: 'failed' });
    expect(r.ids()).toEqual([]);
  });
  it('shows a host error for its own request only', () => {
    r.begin('a', 1, 'unlock', 'locked');
    expect(r.onError('x')).toBe(false); expect(r.onError('x', 'b')).toBe(false);
    expect(r.onError('wrong PIN', 'a')).toBe(true);
    expect(last()).toMatchObject({ phase: 'failed', error: 'wrong PIN', reqId: 'a' });
    expect(r.onError('again', 'a')).toBe(false);
  });
  it('fails when the lock jams, but not because it was jammed before', () => {
    r.begin('a', 1, 'lock', 'jammed');
    r.onState(1, 'jammed'); expect(last()).toMatchObject({ phase: 'pending' });
    r.onState(1, 'locking'); r.onState(1, 'jammed');
    expect(last()).toMatchObject({ phase: 'failed' });
  });
});
