import { parseDoc } from './edit';
import type { FloorPlanDoc } from './types';

// Floor plans live on the host (served at /api/floorplans/<file>, docs/STATE-BUS.md v1.2).
// The shipped sample (public/floorplans/) is the fallback when the host is not reachable.

export const REMOTE_PATH = '/api/floorplans/';
export type FetchFn = (url: string, init?: { cache?: 'no-cache' }) => Promise<{ ok: boolean; status: number; text(): Promise<string> }>;

/** "floorplans/ground.svg" or "ground.svg" -> "ground.svg" */
export const fileName = (path: string): string => path.slice(path.lastIndexOf('/') + 1);
/** Host URLs carry no file extension: floorplan.json -> "floorplan", ground.svg -> "ground". */
export const urlName = (file: string): string => { const f = fileName(file); return f === 'floorplan.json' ? 'floorplan' : f.replace(/\.[^.]*$/, ''); };

/** Same-origin URL of a floor plan file on the host. `rev` busts the browser cache after a save. */
export function remoteUrl(file: string, rev: number | null): string {
  return REMOTE_PATH + encodeURIComponent(urlName(file)) + (rev === null ? '' : '?rev=' + rev);
}

export interface LoadedPlan { doc: FloorPlanDoc; source: 'host' | 'sample' }

/** floorplan.json from the host; the shipped sample when that fails (unreachable, 404, invalid). Throws only when both fail. */
export async function fetchPlan(fetchFn: FetchFn, rev: number | null): Promise<LoadedPlan> {
  try {
    const r = await fetchFn(remoteUrl('floorplan.json', rev), { cache: 'no-cache' });
    if (r.ok) return { doc: parseDoc(JSON.parse(await r.text())), source: 'host' };
  } catch { /* fall through to the sample */ }
  const r = await fetchFn('floorplans/floorplan.json', { cache: 'no-cache' });
  if (!r.ok) throw new Error('floorplans/floorplan.json: HTTP ' + r.status);
  return { doc: parseDoc(JSON.parse(await r.text())), source: 'sample' };
}

/** One SVG: from the host first (by file name), then the shipped path. */
export async function fetchSvg(fetchFn: FetchFn, path: string, rev: number | null, preferRemote = true): Promise<string> {
  if (preferRemote) {
    try {
      const r = await fetchFn(remoteUrl(fileName(path), rev));
      if (r.ok) return await r.text();
    } catch { /* fall through */ }
  }
  const r = await fetchFn(path);
  if (!r.ok) throw new Error('HTTP ' + r.status);
  return await r.text();
}

/** Tracks one save in flight: resolves with the new rev, rejects on a host error carrying the reqId, or on timeout. */
export class SaveTracker {
  private pending: { reqId: string; prev: number; resolve(rev: number): void; reject(e: Error): void; timer: ReturnType<typeof setTimeout> } | null = null;

  begin(reqId: string, prevRev: number, timeoutMs = 10000): Promise<number> {
    this.cancel(new Error('replaced by a newer save'));
    return new Promise<number>((resolve, reject) => {
      const timer = setTimeout(() => { this.pending = null; reject(new Error('the host did not confirm the save (timeout)')); }, timeoutMs);
      this.pending = { reqId, prev: prevRev, resolve, reject, timer };
    });
  }
  /** A `floorplan` message or snapshot revision arrived. */
  onRev(rev: number): void {
    const p = this.pending; if (!p || rev <= p.prev) return;
    clearTimeout(p.timer); this.pending = null; p.resolve(rev);
  }
  /** Returns true when the error belonged to the pending save. */
  onError(message: string, reqId?: string): boolean {
    const p = this.pending; if (!p || !reqId || reqId !== p.reqId) return false;
    clearTimeout(p.timer); this.pending = null; p.reject(new Error(message)); return true;
  }
  cancel(e: Error): void { const p = this.pending; if (p) { clearTimeout(p.timer); this.pending = null; p.reject(e); } }
  get busy(): boolean { return this.pending !== null; }
}
