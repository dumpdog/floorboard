// Door locks (STATE-BUS v1.18): words, tones, the one-line summary for Home, and requests in flight. No DOM.
// The panel never shows a state the lock has not reported: a request stays "pending" until Home Assistant says so, fails, or times out.
// The lock code and the action PIN are never stored here, only in the popup's inputs and in the one command that carries them.
import type { CommandInput, Lock } from './protocol';
import type { Tone } from './security';

type LockLook = Pick<Lock, 'state' | 'online'>;

const LABELS: Record<string, string> = {
  locked: 'Locked', unlocked: 'Unlocked', locking: 'Locking…', unlocking: 'Unlocking…', open: 'Open', opening: 'Opening…', jammed: 'Jammed',
};
export const lockStateLabel = (l: LockLook): string => (!l.online ? 'Offline' : LABELS[l.state] ?? 'Unknown');

export function lockTone(l: LockLook): Extract<Tone, 'ok' | 'warn' | 'bad' | 'muted'> {
  if (!l.online || !(l.state in LABELS)) return 'muted';
  return l.state === 'locked' ? 'ok' : l.state === 'jammed' ? 'bad' : 'warn';
}
/** The shape says the state without the colour: closed shackle, open shackle, warning triangle. Unknown and offline get the triangle's neutral sibling, a shield. */
export const lockIcon = (l: LockLook): 'lock' | 'unlock' | 'alert' | 'shield' => ({ ok: 'lock', warn: 'unlock', bad: 'alert', muted: 'shield' } as const)[lockTone(l)];

export const LOW_BATTERY = 20;
export const lockBatteryLow = (l: Pick<Lock, 'battery'>): boolean => l.battery !== null && l.battery !== undefined && l.battery <= LOW_BATTERY;

/** One line for Home, the worst news first. "All locked" only when every lock says it is locked. */
export function lockSummary(locks: Pick<Lock, 'name' | 'state' | 'online'>[]): string {
  if (locks.length === 0) return '';
  const groups: Record<'jammed' | 'unlocked' | 'locking' | 'unavailable', string[]> = { jammed: [], unlocked: [], locking: [], unavailable: [] };
  for (const l of locks) {
    const tone = lockTone(l);
    if (tone === 'bad') groups.jammed.push(l.name);
    else if (tone === 'muted') groups.unavailable.push(l.name);
    else if (l.state === 'locking') groups.locking.push(l.name);
    else if (tone === 'warn') groups.unlocked.push(l.name);
  }
  const parts = Object.entries(groups).filter(([, n]) => n.length > 0).map(([word, n]) => (n.length === 1 ? n[0] : n.length + ' doors') + ' ' + word);
  return parts.length === 0 ? 'All locked' : parts.join(' · ');
}
/** The worst tone of the house, for the icon next to the summary. */
export function locksTone(locks: LockLook[]): ReturnType<typeof lockTone> {
  const tones = locks.map(lockTone);
  return tones.includes('bad') ? 'bad' : tones.includes('warn') ? 'warn' : tones.includes('muted') ? 'muted' : 'ok';
}

/** Commands. Code and PIN are only present when they are not empty. */
export function lockCommand(id: number, code?: string, reqId?: string): CommandInput {
  return { cmd: 'lock.lock', id, ...(code ? { code } : {}), ...(reqId ? { reqId } : {}) };
}
export function unlockCommand(id: number, code?: string, pin?: string, reqId?: string): CommandInput {
  return { cmd: 'lock.unlock', id, confirm: true, ...(code ? { code } : {}), ...(pin ? { pin } : {}), ...(reqId ? { reqId } : {}) };
}

// ---- requests in flight ----

export const LOCK_TIMEOUT_MS = 10000;
export type LockAction = 'lock' | 'unlock';
/** What the panel knows about the last request for one lock: still waiting, or failed with a message. */
export interface LockOp { reqId: string; action: LockAction; phase: 'pending' | 'failed'; error: string }

const DONE: Record<LockAction, string[]> = { lock: ['locked'], unlock: ['unlocked', 'open'] };

/** Tracks lock/unlock requests, one per lock. A request ends when the lock reports the wanted state (null), jams, the host answers with an error, or nothing happens in time. */
export class LockRequests {
  private pending = new Map<number, { op: LockOp; from: string; timer: ReturnType<typeof setTimeout> }>();
  constructor(private report: (lockId: number, op: LockOp | null) => void, private timeoutMs = LOCK_TIMEOUT_MS) {}

  /** `from` is the state when the request was made: seeing it again says nothing yet (a lock that was already jammed). */
  begin(reqId: string, lockId: number, action: LockAction, from: string): void {
    const old = this.pending.get(lockId); if (old) clearTimeout(old.timer);
    const op: LockOp = { reqId, action, phase: 'pending', error: '' };
    const timer = setTimeout(() => this.fail(lockId, 'No confirmation from the lock. Check the door.'), this.timeoutMs);
    this.pending.set(lockId, { op, from, timer });
    this.report(lockId, op);
  }
  /** True when the error belonged to one of our requests (it is then not a model problem). */
  onError(message: string, reqId?: string): boolean {
    if (!reqId) return false;
    for (const [lockId, p] of this.pending) if (p.op.reqId === reqId) { this.fail(lockId, message); return true; }
    return false;
  }
  /** Call with the state the host reported (after every delta or snapshot; repeats do no harm). */
  onState(lockId: number, state: string): void {
    const p = this.pending.get(lockId); if (!p || state === p.from) return;
    p.from = '';
    if (DONE[p.op.action].includes(state)) { clearTimeout(p.timer); this.pending.delete(lockId); this.report(lockId, null); }
    else if (state === 'jammed') this.fail(lockId, 'The lock is jammed. Check the door.');
  }
  /** Lock ids with a request in flight. */
  ids(): number[] { return [...this.pending.keys()]; }
  private fail(lockId: number, error: string): void {
    const p = this.pending.get(lockId); if (!p) return;
    clearTimeout(p.timer); this.pending.delete(lockId);
    this.report(lockId, { ...p.op, phase: 'failed', error });
  }
}
