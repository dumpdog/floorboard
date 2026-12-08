// Remembered settings. The store is injected so tests need no Capacitor; store.ts wires it to @capacitor/preferences.
import { normaliseHostInput } from './url';

export interface KV { get(key: string): Promise<string | null>; set(key: string, value: string): Promise<void>; remove(key: string): Promise<void> }

const HOST = 'host', KEEP = 'keepAwake';

/** The saved origin, or null if none or if what is stored no longer passes validation. */
export async function loadHost(kv: KV): Promise<string | null> {
  const v = await kv.get(HOST);
  if (!v) return null;
  const r = normaliseHostInput(v);
  if (!r.ok) { await kv.remove(HOST); return null; }
  return r.origin;
}
export async function saveHost(kv: KV, origin: string): Promise<void> {
  const r = normaliseHostInput(origin);
  if (r.ok) await kv.set(HOST, r.origin);
}
export const forgetHost = (kv: KV) => kv.remove(HOST);

/** Keep the screen on: default on (the app is meant for wall panels). */
export async function loadKeepAwake(kv: KV): Promise<boolean> { return (await kv.get(KEEP)) !== 'false'; }
export const saveKeepAwake = (kv: KV, on: boolean) => kv.set(KEEP, on ? 'true' : 'false');
