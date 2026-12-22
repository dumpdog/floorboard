import { describe, it, expect } from 'vitest';
import { subnetHosts, planProbe, runProbe } from './subnet';

describe('subnetHosts', () => {
  it('/24 excludes network, broadcast and self, nearest first', () => {
    const h = subnetHosts('192.0.2.100', 24);
    expect(h).toHaveLength(253);
    expect(h).not.toContain('192.0.2.0'); expect(h).not.toContain('192.0.2.255'); expect(h).not.toContain('192.0.2.100');
    expect(h.slice(0, 4)).toEqual(['192.0.2.99', '192.0.2.101', '192.0.2.98', '192.0.2.102']);
  });
  it('a smaller subnet is respected', () => {
    const h = subnetHosts('10.0.0.5', 29);          // 10.0.0.0-7 -> .1-.6 minus self
    expect(h.sort()).toEqual(['10.0.0.1', '10.0.0.2', '10.0.0.3', '10.0.0.4', '10.0.0.6']);
  });
  it('a larger subnet is capped to the /24 around the device', () => {
    const h = subnetHosts('10.0.5.9', 16);
    expect(h).toHaveLength(253);
    expect(h.every(a => a.startsWith('10.0.5.'))).toBe(true);
  });
  it('bad input gives nothing', () => {
    expect(subnetHosts('nope', 24)).toEqual([]); expect(subnetHosts('10.0.0.1', 31)).toEqual([]);
  });
});

describe('planProbe', () => {
  it('builds origins on the port and skips non-private and loopback interfaces', () => {
    const p = planProbe([{ ip: '192.0.2.7', prefix: 24 }, { ip: '127.0.0.1', prefix: 8 }, { ip: '8.8.8.8', prefix: 24 }, { ip: '169.254.3.3', prefix: 16 }]);
    expect(p).toEqual([]);   // 192.0.2.x is documentation space, not private: nothing planned
    const q = planProbe([{ ip: '10.1.1.7', prefix: 24 }, { ip: '10.1.1.8', prefix: 24 }, { ip: '127.0.0.1', prefix: 8 }]);
    expect(q).toHaveLength(254 - 0);      // .1-.254 minus none: union of both /24 minus each's own, de-duplicated
    expect(q[0]).toMatch(/^http:\/\/10\.1\.1\.\d+:8095$/);
    expect(new Set(q).size).toBe(q.length);
  });
});

describe('runProbe', () => {
  const cands = Array.from({ length: 100 }, (_, i) => `http://10.0.0.${i + 1}:8095`);
  it('finds hosts and respects the concurrency bound', async () => {
    let active = 0, peak = 0;
    const found = await runProbe(cands, async o => { active++; peak = Math.max(peak, active); await new Promise(r => setTimeout(r, 2)); active--; return o.endsWith('.42:8095'); }, { concurrency: 8 });
    expect(found).toEqual(['http://10.0.0.42:8095']);
    expect(peak).toBeLessThanOrEqual(8);
  });
  it('treats probe errors as misses', async () => {
    expect(await runProbe(cands, async () => { throw new Error('x'); })).toEqual([]);
  });
  it('stops when the budget is spent', async () => {
    let t = 0, calls = 0;
    await runProbe(cands, async () => { calls++; t += 100; return false; }, { concurrency: 1, budgetMs: 1000, now: () => t });
    expect(calls).toBe(10);
  });
  it('stops on abort and reports progress', async () => {
    const sig = { aborted: false }; let calls = 0, last = 0;
    await runProbe(cands, async () => { if (++calls === 5) sig.aborted = true; return false; }, { concurrency: 1, signal: sig, onProgress: d => { last = d; } });
    expect(calls).toBe(5); expect(last).toBe(5);
  });
});

import { parseSubnet } from './subnet';
describe('parseSubnet', () => {
  it('understands CIDR, plain and short forms', () => {
    expect(parseSubnet('10.20.30.0/24')).toEqual({ ip: '10.20.30.0', prefix: 24 });
    expect(parseSubnet(' 10.1.2.0 ')).toEqual({ ip: '10.1.2.0', prefix: 24 });
    expect(parseSubnet('10.20.30')).toEqual({ ip: '10.20.30.0', prefix: 24 });
    expect(parseSubnet('10.0.0.0/22')).toEqual({ ip: '10.0.0.0', prefix: 22 });
  });
  it('rejects nonsense', () => {
    for (const s of ['', 'abc', '300.1.1.1', '10.0.0.0/31', '10.0.0.0/4', '10.0']) expect(parseSubnet(s), s).toBeNull();
  });
});

import { sweepNote } from './subnet';
describe('sweepNote', () => {
  it('says "no host found" only after a full sweep', () => {
    expect(sweepNote(0, 253, 253)).toBe('No host found. Enter its address below.');
    expect(sweepNote(0, 240, 253)).toBe('Checked 240 of 253 addresses — no host found. Enter its address below.');
  });
  it('reports hosts, and a partial sweep alongside them', () => {
    expect(sweepNote(2, 253, 253)).toBe('Found 2. Tap one to connect.');
    expect(sweepNote(1, 100, 506)).toBe('Found 1. Checked 100 of 506 addresses. Tap one to connect.');
  });
});
