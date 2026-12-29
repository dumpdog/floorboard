// @vitest-environment happy-dom
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { store } from './store.svelte';
import { ui } from './ui.svelte';
import { wall } from './wall.svelte';
import { defaultWallPrefs } from './wall-display';
import type { Transport, TransportHandlers } from './transport';

class Fake implements Transport {
  label = 'fake'; sent: string[] = []; h!: TransportHandlers;
  start(h: TransportHandlers) { this.h = h; }
  send(j: string) { this.sent.push(j); }
  stop() {}
  last() { return JSON.parse(this.sent[this.sent.length - 1]); }
  say(o: object) { this.h.onFrame('HP1|1|1|1|' + JSON.stringify({ v: 1, ...o })); }
}
const t = new Fake();
vi.useFakeTimers();
store.start(t);
const alarm = (state: string) => { store.data.alarms = [{ id: 1, name: 'House', roomId: 1, online: true, state } as never]; };

beforeEach(() => {
  t.h.onOnline(true); t.sent = []; store.errors = []; store.data.alarms = []; ui.popup = null; store.settingsUnlocked = false;
  store.hostState = { configured: true, adminEnabled: true, isSamplePlan: false, hasActionPin: true };
  wall.prefs = defaultWallPrefs(); wall.wake();
});

describe('verifyPin', () => {
  it('resolves on pinResult', async () => {
    const p = store.verifyPin('2468'), c = t.last();
    expect(c).toMatchObject({ cmd: 'pin.verify', pin: '2468' });
    t.say({ type: 'pinResult', reqId: c.reqId, ok: true });
    await expect(p).resolves.toBeUndefined();
  });
  it('rejects with the host message, and only for its own request; nothing is logged or resynced', async () => {
    const p = store.verifyPin('0000'), reqId = t.last().reqId; let settled = false;
    p.catch(() => { settled = true; });
    t.say({ type: 'pinResult', reqId: 'other', ok: true }); await Promise.resolve(); expect(settled).toBe(false);
    t.say({ type: 'error', reqId, message: 'wrong PIN' });
    await expect(p).rejects.toThrow('wrong PIN');
    expect(store.errors).toEqual([]); expect(t.sent.length).toBe(1);
  });
  it('rejects after 10 s, when the connection drops and when offline', async () => {
    const a = expect(store.verifyPin('1')).rejects.toThrow('No answer'); vi.advanceTimersByTime(10_000); await a;
    const b = expect(store.verifyPin('1')).rejects.toThrow('Connection lost'); t.h.onOnline(false); await b;
    await expect(store.verifyPin('1')).rejects.toThrow('Not connected');
  });
});

describe('idle', () => {
  const later = (min: number) => { vi.advanceTimersByTime(min * 60_000); wall.step(Date.now()); };
  it('never starts while switched off', () => { later(60); expect(wall.active).toBe(false); });
  it('starts after the idle time and locks the settings', () => {
    wall.set({ enabled: true, idleMinutes: 2 }); store.settingsUnlocked = true;
    later(1.9); expect(wall.active).toBe(false);
    wall.noteInput(); later(1.9); expect(wall.active).toBe(false);
    later(0.2); expect(wall.active).toBe(true); expect(store.settingsUnlocked).toBe(false);
  });
  it('waits while an alarm is urgent and counts from the end of it', () => {
    wall.set({ enabled: true, idleMinutes: 1 }); alarm('triggered');
    later(5); expect(wall.active).toBe(false); wall.show(); expect(wall.active).toBe(false);
    alarm('disarmed'); later(0.5); expect(wall.active).toBe(false); later(0.6); expect(wall.active).toBe(true);
  });
  it('locks the settings after 10 idle minutes, also with a keypad left open', () => {
    store.settingsUnlocked = true; ui.popup = { t: 'keypad', alarmId: 1, action: 'arm' };
    later(9.9); expect(store.settingsUnlocked).toBe(true); later(0.2); expect(store.settingsUnlocked).toBe(false);
  });
});

describe('settings lock', () => {
  it('needs the option and a PIN on the host', () => {
    expect(wall.locked).toBe(false);
    wall.prefs = { ...wall.prefs, lockSettings: true }; expect(wall.locked).toBe(true);
    store.hostState = { ...store.hostState!, hasActionPin: false }; expect(wall.locked).toBe(false);
  });
  it('switching it on keeps the open page open until the next lock', () => {
    wall.set({ lockSettings: true }); expect(wall.locked).toBe(false);
    wall.show(); expect(wall.locked).toBe(true);
  });
});
