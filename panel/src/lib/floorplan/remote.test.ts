import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { BusClient, UPLINK_CHUNK } from '../bus-client';
import { emptyModel } from '../model';
import type { Transport, TransportHandlers } from '../transport';
import { FrameAssembler } from '../frames';
import { fetchPlan, fetchSvg, fileName, remoteUrl, SaveTracker, urlName, type FetchFn } from './remote';

const GOOD = JSON.stringify({ version: 1, floors: [{ id: 'g', name: 'G', svg: 'floorplans/g.svg', viewBox: '0 0 10 10' }], rooms: [], devices: [] });
const res = (ok: boolean, body = '', status = ok ? 200 : 404) => ({ ok, status, text: async () => body });

describe('urls', () => {
  it('builds host urls with an optional rev', () => {
    expect(remoteUrl('floorplan.json', null)).toBe('/api/floorplans/floorplan');
    expect(remoteUrl('a b.svg', 3)).toBe('/api/floorplans/a%20b?rev=3');
    expect(urlName('floorplan.json')).toBe('floorplan'); expect(urlName('floorplans/test-house.svg')).toBe('test-house'); expect(remoteUrl('test-house.svg', null)).not.toContain('.');
    expect(fileName('floorplans/test-house.svg')).toBe('test-house.svg'); expect(fileName('x.svg')).toBe('x.svg');
  });
});

describe('fetchPlan / fetchSvg', () => {
  it('prefers the host', async () => {
    const calls: string[] = [];
    const f: FetchFn = async (u) => { calls.push(u); return res(true, GOOD); };
    const p = await fetchPlan(f, 4);
    expect(p.source).toBe('host'); expect(calls).toEqual(['/api/floorplans/floorplan?rev=4']);
  });
  it('falls back to the shipped sample on 404, network error or an invalid document', async () => {
    for (const first of [() => res(false), () => { throw new Error('net'); }, () => res(true, '{"nope":1}'), () => res(true, 'not json')]) {
      const f: FetchFn = async (u) => { if (u.includes('/api/')) return first(); return res(true, GOOD); };
      const p = await fetchPlan(f, null); expect(p.source).toBe('sample'); expect(p.doc.floors[0].id).toBe('g');
    }
  });
  it('throws when both sources fail', async () => {
    await expect(fetchPlan(async () => res(false), null)).rejects.toThrow('HTTP 404');
  });
  it('fetches svgs from the host by file name, then from the shipped path', async () => {
    const calls: string[] = [];
    const f: FetchFn = async (u) => { calls.push(u); return u.includes('/api/') ? res(false) : res(true, '<svg/>'); };
    expect(await fetchSvg(f, 'floorplans/g.svg', 2)).toBe('<svg/>');
    expect(calls).toEqual(['/api/floorplans/g?rev=2', 'floorplans/g.svg']);
    calls.length = 0; await fetchSvg(f, 'floorplans/g.svg', 2, false); expect(calls).toEqual(['floorplans/g.svg']);
  });
});

describe('SaveTracker', () => {
  beforeEach(() => vi.useFakeTimers()); afterEach(() => vi.useRealTimers());
  it('resolves on a newer rev and ignores an old one', async () => {
    const t = new SaveTracker(); const p = t.begin('a', 3);
    t.onRev(3); expect(t.busy).toBe(true); t.onRev(4);
    await expect(p).resolves.toBe(4); expect(t.busy).toBe(false);
  });
  it('rejects on an error with the same reqId only', async () => {
    const t = new SaveTracker(); const p = t.begin('a', 1);
    expect(t.onError('x', 'other')).toBe(false); expect(t.onError('x')).toBe(false);
    expect(t.onError('floors[] is missing', 'a')).toBe(true);
    await expect(p).rejects.toThrow('floors[] is missing');
  });
  it('times out', async () => {
    const t = new SaveTracker(); const p = t.begin('a', 1, 5000); const assertion = expect(p).rejects.toThrow('timeout');
    await vi.advanceTimersByTimeAsync(5001); await assertion;
  });
  it('a new save replaces the pending one', async () => {
    const t = new SaveTracker(); const a = t.begin('a', 1); const aa = expect(a).rejects.toThrow('replaced'); const b = t.begin('b', 1); t.onRev(2);
    await aa; await expect(b).resolves.toBe(2);
  });
});

class Fake implements Transport {
  label = 'fake'; sent: string[] = []; h!: TransportHandlers;
  start(h: TransportHandlers) { this.h = h; } send(j: string) { this.sent.push(j); } stop() {}
}
const frame = (id: number, json: string) => `HP1|${id}|1|1|${json}`;

describe('BusClient floor plan support', () => {
  it('reports floorplanRev from the snapshot and from floorplan messages', () => {
    const t = new Fake(); const revs: number[] = [];
    const c = new BusClient(t, emptyModel(), { floorplan: (r) => revs.push(r) }); c.start();
    t.h.onFrame(frame(1, JSON.stringify({ v: 1, type: 'snapshot', seq: 1, rooms: [], lights: [], scenes: [], media: [], players: [], floorplanRev: 5 })));
    t.h.onFrame(frame(2, JSON.stringify({ v: 1, type: 'floorplan', rev: 6 })));
    t.h.onFrame(frame(3, JSON.stringify({ v: 1, type: 'snapshot', seq: 2, rooms: [], lights: [], scenes: [], media: [], players: [] })));
    expect(revs).toEqual([5, 6]);
  });
  it('sends a long command as uplink frames that reassemble to the original, and short ones as is', () => {
    const t = new Fake(); const c = new BusClient(t, emptyModel()); c.start();
    c.send({ cmd: 'floorplan.get' }); expect(t.sent).toEqual(['{"cmd":"floorplan.get"}']);
    t.sent.length = 0;
    const json = 'x'.repeat(30000); c.send({ cmd: 'floorplan.save', json, reqId: 'r' });
    expect(t.sent.length).toBeGreaterThan(10); expect(t.sent.every((s) => s.length <= UPLINK_CHUNK + 20)).toBe(true);
    const a = new FrameAssembler(); let out: string | null = null; for (const s of t.sent) out = a.push(s);
    expect(JSON.parse(out as string)).toEqual({ cmd: 'floorplan.save', json, reqId: 'r' });
  });
});
