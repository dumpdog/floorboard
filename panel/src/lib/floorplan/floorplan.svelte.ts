import { store } from '../store.svelte';
import { loadLocal, saveLocal, serializeDoc, STORAGE_KEY } from './edit';
import { fetchPlan, fetchSvg, type FetchFn } from './remote';
import { FLOOR_KEY, neighbour, orderFloors, parseRemembered, pickFloor, planKey, remember, type Dir } from './floors';
import type { Floor, FloorPlanDoc } from './types';

const cleanSvg = (t: string) => t.replace(/<\?xml[^>]*\?>/g, '').replace(/<!DOCTYPE[^>]*>/gi, '').replace(/<script[\s\S]*?<\/script>/gi, '');
const doFetch: FetchFn = (url, init) => fetch(url, init);

class FloorPlanStore {
  doc = $state<FloorPlanDoc | null>(null);
  svgs = $state<Record<string, string>>({});
  floorId = $state('');
  /** direction of the last floor change: 1 = went up, -1 = went down (drives the slide animation) */
  slide = $state<1 | -1>(1);
  editing = $state(false);
  error = $state('');
  /** true when the document comes from a localStorage draft instead of the host / shipped sample */
  edited = $state(false);
  /** where the loaded document came from */
  source = $state<'host' | 'sample' | ''>('');
  /** revision of the loaded document on the host (null = unknown / sample) */
  loadedRev = $state<number | null>(null);
  /** the host has a newer plan than the one shown (a draft is open, so it was not replaced) */
  stale = $state(false);
  saving = $state(false);
  private loading = false;

  constructor() {
    // every revision the host reports (snapshot or a `floorplan` message after any panel saved)
    store.floorplanListener = (rev) => { void this.onRev(rev); };
  }

  async load(): Promise<void> {
    if (this.doc || this.loading) return;
    this.loading = true;
    try {
      const local = loadLocal(typeof localStorage === 'undefined' ? undefined : localStorage);
      const rev = store.floorplanRev;
      if (local) { this.doc = local; this.edited = true; this.source = ''; }
      else {
        const p = await fetchPlan(doFetch, rev);
        this.doc = p.doc; this.source = p.source; this.loadedRev = p.source === 'host' ? rev : null;
      }
      this.floorId = pickFloor(this.doc, this.floorId ? undefined : store.route.floor, this.remembered(), this.floorId);
      this.error = '';
      for (const f of this.doc.floors) void this.ensureSvg(f.svg);
    } catch (e) { this.error = e instanceof Error ? e.message : String(e); }
    finally { this.loading = false; }
  }

  private remembered(): string | undefined {
    if (!this.doc) return undefined;
    try { return parseRemembered(localStorage.getItem(FLOOR_KEY))[planKey(this.doc)]; } catch { return undefined; }
  }

  /** Show another floor (no-op for the current one or an unknown id) and remember it for this device. */
  setFloor(id: string): boolean {
    const doc = this.doc;
    if (!doc || id === this.floorId || !doc.floors.some((f) => f.id === id)) return false;
    const o = orderFloors(doc.floors);
    this.slide = o.findIndex((f) => f.id === id) > o.findIndex((f) => f.id === this.floorId) ? 1 : -1;
    this.floorId = id;
    try { localStorage.setItem(FLOOR_KEY, remember(localStorage.getItem(FLOOR_KEY), planKey(doc), id)); } catch { /* storage may be blocked */ }
    return true;
  }

  /** The floor one level up or down from the current one, or null at the top / bottom. */
  neighbour(dir: Dir): Floor | null { return this.doc ? neighbour(orderFloors(this.doc.floors), this.floorId, dir) : null; }

  async ensureSvg(path: string): Promise<void> {
    if (this.svgs[path] !== undefined) return;
    try {
      this.svgs[path] = cleanSvg(await fetchSvg(doFetch, path, store.floorplanRev, this.source !== 'sample'));
    } catch (e) { this.error = path + ': ' + (e instanceof Error ? e.message : String(e)); }
  }

  /** The host reports a revision: reload unless a draft is open (then only flag it) or we already have it. */
  async onRev(rev: number): Promise<void> {
    if (this.saving) return;                       // our own save reloads itself
    if (this.doc === null) return;                 // not opened yet: load() will use store.floorplanRev
    if (this.loadedRev === rev) { this.stale = false; return; }
    if (this.edited) { this.stale = true; return; }   // never overwrite an open draft
    await this.reload();
  }

  /** Drop the cached document and SVGs and load them again (from the host, else the sample). */
  async reload(): Promise<void> {
    this.doc = null; this.svgs = {}; this.stale = false; this.loading = false;
    await this.load();
  }

  /** Replace the document (edit mode) and keep it in localStorage as a draft. */
  set(doc: FloorPlanDoc): void {
    this.doc = doc; this.edited = true;
    saveLocal(typeof localStorage === 'undefined' ? undefined : localStorage, doc);
  }

  /** "Save to host": send the document, wait for the host's confirmation, clear the draft and reload from the host. */
  async saveToHost(): Promise<number> {
    if (!this.doc) throw new Error('nothing to save');
    this.saving = true;
    try {
      const rev = await store.saveFloorplan(serializeDoc(this.doc));
      try { localStorage.removeItem(STORAGE_KEY); } catch { /* ignore */ }
      this.edited = false; this.stale = false;
      await this.reload();
      return rev;
    } finally { this.saving = false; }
  }

  async resetToDefault(): Promise<void> {
    try { localStorage.removeItem(STORAGE_KEY); } catch { /* ignore */ }
    this.edited = false;
    await this.reload();
  }
}

export const floorplan = new FloorPlanStore();
