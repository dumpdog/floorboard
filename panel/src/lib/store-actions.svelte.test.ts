// @vitest-environment happy-dom
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { store } from './store.svelte';
import type { Transport, TransportHandlers } from './transport';

class Fake implements Transport {
  label = 'fake'; sent: string[] = []; h!: TransportHandlers;
  start(h: TransportHandlers) { this.h = h; }
  send(j: string) { this.sent.push(j); }
  stop() {}
  last() { return JSON.parse(this.sent[this.sent.length - 1]); }
  say(o: object) { this.h.onFrame('HP1|1|1|1|' + JSON.stringify(o)); }
}

const t = new Fake();
vi.useFakeTimers();
store.start(t);
store.data.scenes = [{ id: 1, name: 'Dinner', roomId: 5, type: 'scene', active: false }, { id: 2, name: 'Close up', roomId: 5, type: 'script', active: false, confirm: true }];

beforeEach(() => { t.h.onOnline(true); t.sent = []; });
afterEach(() => { vi.runOnlyPendingTimers(); vi.runOnlyPendingTimers(); });

describe('tapScene', () => {
  it('runs an ordinary scene at once, without a confirm field', () => {
    expect(store.tapScene(1)).toBe(true);
    expect(t.last()).toEqual({ cmd: 'scene.recall', id: 1 });
  });
  it('asks for a second tap, ignores a double tap, then sends confirm', () => {
    expect(store.tapScene(2)).toBe(false); expect(store.armedScene).toBe(2);
    vi.advanceTimersByTime(100); expect(store.tapScene(2)).toBe(false); expect(t.sent).toEqual([]);
    vi.advanceTimersByTime(400); expect(store.tapScene(2)).toBe(true);
    expect(t.last()).toEqual({ cmd: 'scene.recall', id: 2, confirm: true }); expect(store.armedScene).toBeNull();
  });
  it('forgets the first tap after 5 s', () => {
    store.tapScene(2); vi.advanceTimersByTime(5001);
    expect(store.armedScene).toBeNull(); expect(store.tapScene(2)).toBe(false); expect(t.sent).toEqual([]);
  });
  it('passes a pin on', () => { store.recallScene(2, true, '1234'); expect(t.last()).toEqual({ cmd: 'scene.recall', id: 2, confirm: true, pin: '1234' }); });
});

describe('runGroup', () => {
  it('shows the outcome and clears it', () => {
    store.runGroup('lightsOff', { all: true });
    const c = t.last(); expect(c).toMatchObject({ cmd: 'group.run', action: 'lightsOff', scope: { all: true } });
    expect(store.group?.busy).toBe(true);
    store.runGroup('mediaOff', { all: true }); expect(t.sent.length).toBe(1);   // one at a time
    t.say({ v: 1, type: 'groupResult', reqId: 'other', total: 1, ok: 1, failed: [] }); expect(store.group?.busy).toBe(true);
    t.say({ v: 1, type: 'groupResult', reqId: c.reqId, total: 3, ok: 3, failed: [] });
    expect(store.group).toMatchObject({ key: 'all', busy: false, bad: false, text: 'Lights off' });
    vi.advanceTimersByTime(4001); expect(store.group).toBeNull();
  });
  it('names the devices that failed', () => {
    store.runGroup('lightsLevel', { roomIds: [5] }, { level: 0.5 });
    const c = t.last(); expect(c.level).toBe(0.5);
    t.say({ v: 1, type: 'groupResult', reqId: c.reqId, total: 2, ok: 1, failed: [{ k: 'light', id: 9, name: 'Lamp' }] });
    expect(store.group).toMatchObject({ key: '5', bad: true, text: '1 of 2 done. Failed: Lamp' });
    expect(store.errors[0]).toContain('Lamp');
  });
  it('shows a refusal without asking for a new snapshot', () => {
    store.runGroup('lockAll', { all: true }); const c = t.last(); t.sent = [];
    t.say({ v: 1, type: 'error', reqId: c.reqId, message: 'this source has no locks' });
    expect(store.group).toMatchObject({ busy: false, bad: true, text: 'this source has no locks' }); expect(t.sent).toEqual([]);
  });
  it('does not stay busy when the connection drops', () => {
    store.runGroup('lightsOff', { all: true }); t.h.onOnline(false);
    expect(store.group).toMatchObject({ busy: false, bad: true });
    t.sent = []; store.runGroup('lightsOff', { all: true }); expect(t.sent).toEqual([]);   // offline: nothing goes out
  });
});
