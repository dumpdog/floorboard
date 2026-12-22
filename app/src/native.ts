// Platform glue: native HTTP, Preferences, keep-awake and the local-network plugin. Everything else is in pure modules.
import { Capacitor, CapacitorHttp, registerPlugin } from '@capacitor/core';
import { Preferences } from '@capacitor/preferences';
import { KeepAwake } from '@capacitor-community/keep-awake';
import type { HttpGet } from './lib/validate';
import type { KV } from './lib/storage';
import type { Iface } from './lib/subnet';

export const isNative = () => Capacitor.isNativePlatform();

/** Native GET (no CORS, own timeouts); plain fetch when running in a desktop browser during development. */
export const httpGet: HttpGet = async (url, timeoutMs) => {
  if (isNative()) {
    const r = await CapacitorHttp.get({ url, responseType: 'text', connectTimeout: timeoutMs, readTimeout: timeoutMs });
    return { status: r.status, text: typeof r.data === 'string' ? r.data : JSON.stringify(r.data ?? '') };
  }
  const ac = new AbortController(), t = setTimeout(() => ac.abort(), timeoutMs);
  try { const r = await fetch(url, { signal: ac.signal }); return { status: r.status, text: await r.text() }; } finally { clearTimeout(t); }
};

export const kv: KV = {
  async get(key) { return (await Preferences.get({ key })).value; },
  async set(key, value) { await Preferences.set({ key, value }); },
  async remove(key) { await Preferences.remove({ key }); },
};

export async function setKeepAwake(on: boolean): Promise<void> {
  if (!isNative()) return;
  try { if (on) await KeepAwake.keepAwake(); else await KeepAwake.allowSleep(); } catch { /* unsupported: ignore */ }
}

export interface LocalNetworkAccess { granted: boolean; permanentlyDenied?: boolean }
interface LocalNetworkPlugin {
  getInterfaces(): Promise<{ interfaces: Iface[] }>;
  checkLocalNetworkPermission(): Promise<LocalNetworkAccess>;
  requestLocalNetworkPermission(): Promise<LocalNetworkAccess>;
  openAppSettings(): Promise<void>;
}
const LocalNetwork = registerPlugin<LocalNetworkPlugin>('LocalNetwork');

/** The device's IPv4 interfaces (Wi-Fi/Ethernet). Empty when unknown, so only manual entry works. */
export async function localInterfaces(): Promise<Iface[]> {
  if (!isNative()) return [];
  try { return (await LocalNetwork.getInterfaces()).interfaces ?? []; } catch { return []; }
}

/** Android 17's local network permission; with `request` the system asks if it may. Always granted on older Android and in a browser. */
export async function localNetworkAccess(request: boolean): Promise<LocalNetworkAccess> {
  if (!isNative()) return { granted: true };
  try { return await (request ? LocalNetwork.requestLocalNetworkPermission() : LocalNetwork.checkLocalNetworkPermission()); } catch { return { granted: true }; }
}

export async function openAppSettings(): Promise<void> {
  try { await LocalNetwork.openAppSettings(); } catch { /* not available */ }
}
