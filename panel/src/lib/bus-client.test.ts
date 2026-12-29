import { describe, expect, it } from 'vitest';
import { BusClient } from './bus-client';
import { emptyModel } from './model';
import { parseHash } from './route';
import type { Transport, TransportHandlers } from './transport';

class Fake implements Transport {
  label = 'fake'; sent: string[] = []; h!: TransportHandlers;
  start(h: TransportHandlers) { this.h = h; }
  send(j: string) { this.sent.push(j); }
  stop() {}
}
const frames = (id: number, json: string, size = 40) => {
  const parts = Math.max(1, Math.ceil(json.length / size));
  return Array.from({ length: parts }, (_, i) => `HP1|${id}|${i + 1}|${parts}|${json.slice(i * size, (i + 1) * size)}`);
};
const snapshot = { v: 1, type: 'snapshot', seq: 1, rooms: [{ id: 1, name: 'A' }], lights: [{ id: 2, name: 'L', roomId: 1, level: 0, on: false, online: true }], scenes: [], media: [], players: [] };

describe('BusClient', () => {
  it('says hello when the host comes online and applies a chunked snapshot', () => {
    const t = new Fake(); const m = emptyModel(); let clock = 0;
    const c = new BusClient(t, m, {}, () => clock); c.start();
    t.h.onOnline(true);
    expect(JSON.parse(t.sent[0])).toEqual({ cmd: 'hello', client: 'web' });
    for (const f of frames(1, JSON.stringify(snapshot))) t.h.onFrame(f);
    expect(m.loaded).toBe(true); expect(m.lights).toHaveLength(1);
  });

  it('applies deltas and re-requests hello on a seq gap, throttled to 1 per second', () => {
    const t = new Fake(); const m = emptyModel(); let clock = 5000;
    const c = new BusClient(t, m, {}, () => clock); c.start(); t.h.onOnline(true);
    for (const f of frames(1, JSON.stringify(snapshot))) t.h.onFrame(f);
    for (const f of frames(2, JSON.stringify({ v: 1, type: 'delta', seq: 2, changes: [{ k: 'light', id: 2, prop: 'level', value: 0.5 }] }))) t.h.onFrame(f);
    expect(m.lights[0].level).toBe(0.5); expect(t.sent).toHaveLength(1);
    clock += 2000;
    for (const f of frames(3, JSON.stringify({ v: 1, type: 'delta', seq: 9, changes: [] }))) t.h.onFrame(f);
    expect(t.sent).toHaveLength(2);
    for (const f of frames(4, JSON.stringify({ v: 1, type: 'delta', seq: 20, changes: [] }))) t.h.onFrame(f);
    expect(t.sent).toHaveLength(2);   // throttled
  });

  it('asks for hello when a frame is lost', () => {
    const t = new Fake(); const m = emptyModel(); let clock = 0;
    const c = new BusClient(t, m, {}, () => clock); c.start();
    const f = frames(1, JSON.stringify(snapshot), 30);
    t.h.onFrame(f[0]); clock += 5000; t.h.onFrame(f[2]);
    expect(t.sent.map((s) => JSON.parse(s).cmd)).toEqual(['hello']); expect(m.loaded).toBe(false);
  });

  it('reports host errors with their reqId', () => {
    const t = new Fake(); const errs: string[] = [];
    const c = new BusClient(t, emptyModel(), { error: (m, r) => errs.push(m + '/' + r) }); c.start();
    for (const f of frames(1, JSON.stringify({ v: 1, type: 'error', reqId: 'r1', message: 'nope' }))) t.h.onFrame(f);
    expect(errs).toEqual(['nope/r1']);
  });

  it('delivers panelDefaults from both snapshots and live panelDefaults messages', () => {
    const t = new Fake(); const defaults: Array<{ style?: string; theme?: string; homeMode?: string }> = [];
    const c = new BusClient(t, emptyModel(), { panelDefaults: (d) => defaults.push(d) }); c.start();
    for (const f of frames(1, JSON.stringify({ ...snapshot, panelDefaults: { style: 'studio', theme: 'light' } }))) t.h.onFrame(f);
    for (const f of frames(2, JSON.stringify({ v: 1, type: 'panelDefaults', style: 'glass', theme: 'dark' }))) t.h.onFrame(f);
    expect(defaults).toEqual([{ style: 'studio', theme: 'light' }, { style: 'glass', theme: 'dark' }]);
  });

  it('delivers hostState and panelDefaults.homeMode from snapshots and live broadcasts (v1.13)', () => {
    const t = new Fake();
    const defaults: Array<{ style?: string; theme?: string; homeMode?: string }> = [];
    const states: Array<{ configured: boolean; adminEnabled: boolean; isSamplePlan: boolean }> = [];
    const c = new BusClient(t, emptyModel(), {
      panelDefaults: (d) => defaults.push(d),
      hostState: (h) => states.push(h),
    });
    c.start();
    for (const f of frames(1, JSON.stringify({
      ...snapshot,
      panelDefaults: { style: 'studio', theme: 'dark', homeMode: 'rooms' },
      hostState: { configured: false, adminEnabled: true, isSamplePlan: true },
    }))) t.h.onFrame(f);
    for (const f of frames(2, JSON.stringify({ v: 1, type: 'hostState', configured: true, adminEnabled: true, isSamplePlan: false }))) t.h.onFrame(f);
    for (const f of frames(3, JSON.stringify({ v: 1, type: 'panelDefaults', style: 'studio', theme: 'light', homeMode: 'plan' }))) t.h.onFrame(f);

    expect(states).toEqual([
      { configured: false, adminEnabled: true, isSamplePlan: true },
      { configured: true, adminEnabled: true, isSamplePlan: false },
    ]);
    expect(defaults).toEqual([
      { style: 'studio', theme: 'dark', homeMode: 'rooms' },
      { style: 'studio', theme: 'light', homeMode: 'plan' },
    ]);
  });

  it('delivers hasActionPin on hostState and pinResult messages', () => {
    const t = new Fake();
    const states: Array<{ configured: boolean; adminEnabled: boolean; isSamplePlan: boolean; hasActionPin?: boolean }> = [];
    const pins: Array<{ reqId?: string; ok: boolean }> = [];
    const c = new BusClient(t, emptyModel(), {
      hostState: (h) => states.push(h),
      pinResult: (r) => pins.push({ reqId: r.reqId, ok: r.ok }),
    });
    c.start();
    for (const f of frames(1, JSON.stringify({
      ...snapshot,
      hostState: { configured: true, adminEnabled: true, isSamplePlan: false, hasActionPin: true },
    }))) t.h.onFrame(f);
    for (const f of frames(2, JSON.stringify({ v: 1, type: 'pinResult', reqId: 'p1', ok: true }))) t.h.onFrame(f);

    expect(states).toEqual([{ configured: true, adminEnabled: true, isSamplePlan: false, hasActionPin: true }]);
    expect(pins).toEqual([{ reqId: 'p1', ok: true }]);
  });
});

describe('route', () => {
  it('parses hashes', () => {
    expect(parseHash('')).toEqual({ page: 'home' }); expect(parseHash('#/media')).toEqual({ page: 'media' });
    expect(parseHash('#/room/52515')).toEqual({ page: 'room', roomId: 52515 }); expect(parseHash('#/room')).toEqual({ page: 'home' });
  });
});
