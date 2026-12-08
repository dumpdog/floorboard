import { describe, it, expect } from 'vitest';
import { loadHost, saveHost, forgetHost, loadKeepAwake, saveKeepAwake, type KV } from './storage';

const mem = (): KV & { m: Map<string, string> } => { const m = new Map<string, string>(); return { m,
  get: async k => m.get(k) ?? null, set: async (k, v) => { m.set(k, v); }, remove: async k => { m.delete(k); } }; };

describe('stored host', () => {
  it('round trips a normalised origin', async () => {
    const kv = mem(); await saveHost(kv, 'http://10.0.0.5:8095/x'); expect(await loadHost(kv)).toBe('http://10.0.0.5:8095');
  });
  it('ignores invalid input on save', async () => {
    const kv = mem(); await saveHost(kv, 'ftp://x'); expect(await loadHost(kv)).toBeNull();
  });
  it('drops a stored value that no longer validates', async () => {
    const kv = mem(); kv.m.set('host', 'http://public.example.com'); expect(await loadHost(kv)).toBeNull(); expect(kv.m.has('host')).toBe(false);
  });
  it('forgets', async () => {
    const kv = mem(); await saveHost(kv, '10.0.0.5'); await forgetHost(kv); expect(await loadHost(kv)).toBeNull();
  });
  it('keep awake defaults to on', async () => {
    const kv = mem(); expect(await loadKeepAwake(kv)).toBe(true); await saveKeepAwake(kv, false); expect(await loadKeepAwake(kv)).toBe(false);
  });
});
