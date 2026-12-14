import type { ModelData } from './model';
import { roomLights } from './model';

/** Quick actions the user pins to the top or bottom bar. `id` is a scene, light or media room id, or a room id for `roomoff` ("all lights off"). */
export type FavKind = 'scene' | 'light' | 'roomoff' | 'media';
export interface Favourite { k: FavKind; id: number }

/** localStorage key (per device): a JSON array such as `[{"k":"scene","id":12},{"k":"light","id":7}]`, in display order. */
export const FAVOURITES_KEY = 'fb_favourites';
export const MAX_FAVOURITES = 12;
const KINDS: readonly FavKind[] = ['scene', 'light', 'roomoff', 'media'];

export const sameFav = (a: Favourite, b: Favourite): boolean => a.k === b.k && a.id === b.id;

/** Reads the stored list; wrong shapes, unknown kinds and duplicates are dropped, the order is kept. */
export function parseFavourites(raw: string | null | undefined): Favourite[] {
  if (!raw) return [];
  try {
    const a = JSON.parse(raw) as unknown;
    if (!Array.isArray(a)) return [];
    const out: Favourite[] = [];
    for (const x of a) {
      const o = x as Record<string, unknown>;
      if (o && typeof o === 'object' && KINDS.includes(o.k as FavKind) && typeof o.id === 'number' && Number.isFinite(o.id) && !out.some((f) => f.k === o.k && f.id === o.id)) out.push({ k: o.k as FavKind, id: o.id });
      if (out.length >= MAX_FAVOURITES) break;
    }
    return out;
  } catch { return []; }
}
export const serialiseFavourites = (list: Favourite[]): string => JSON.stringify(list.map((f) => ({ k: f.k, id: f.id })));

export const isFavourite = (list: Favourite[], f: Favourite): boolean => list.some((x) => sameFav(x, f));
/** Appends (no duplicates, at most MAX_FAVOURITES). */
export function addFavourite(list: Favourite[], f: Favourite): Favourite[] { return isFavourite(list, f) || list.length >= MAX_FAVOURITES ? list : [...list, { k: f.k, id: f.id }]; }
export const removeFavourite = (list: Favourite[], f: Favourite): Favourite[] => list.filter((x) => !sameFav(x, f));
export const toggleFavourite = (list: Favourite[], f: Favourite): Favourite[] => (isFavourite(list, f) ? removeFavourite(list, f) : addFavourite(list, f));
/** Moves the item one place earlier (-1) or later (+1); no change at the ends. */
export function moveFavourite(list: Favourite[], f: Favourite, dir: -1 | 1): Favourite[] {
  const i = list.findIndex((x) => sameFav(x, f)), j = i + dir;
  if (i < 0 || j < 0 || j >= list.length) return list;
  const out = list.slice(); [out[i], out[j]] = [out[j], out[i]]; return out;
}

export interface ResolvedFavourite { fav: Favourite; label: string; icon: string; active: boolean; online: boolean }

/** The player that a media room's play/pause drives: its own (v1.14), else the one its current source is linked to, else the first linked source. */
export function mediaRoomPlayerId(m: ModelData, mediaRoomId: number): string {
  const r = m.media.find((x) => x.id === mediaRoomId);
  if (!r) return '';
  return r.playerId || (r.sources.find((s) => s.id === r.sourceId)?.playerId ?? r.sources.find((s) => s.playerId)?.playerId ?? '');
}

/** Label, icon and state of each favourite from the live model. Favourites whose scene, light, room or media room no longer exists are left out (but stay stored). */
export function resolveFavourites(list: Favourite[], m: ModelData): ResolvedFavourite[] {
  const out: ResolvedFavourite[] = [];
  for (const fav of list) {
    if (fav.k === 'scene') { const s = m.scenes.find((x) => x.id === fav.id); if (s) out.push({ fav, label: s.name, icon: 'scene', active: s.active, online: true }); }
    else if (fav.k === 'light') { const l = m.lights.find((x) => x.id === fav.id); if (l) out.push({ fav, label: l.name, icon: 'bulb', active: l.online && l.on, online: l.online }); }
    else if (fav.k === 'roomoff') { const r = m.rooms.find((x) => x.id === fav.id); if (r) out.push({ fav, label: r.name + ' off', icon: 'power', active: false, online: roomLights(m, r.id).length > 0 }); }
    else { const r = m.media.find((x) => x.id === fav.id); if (r) { const pid = mediaRoomPlayerId(m, r.id); const pl = pid ? m.players.find((p) => p.id === pid) : undefined; out.push({ fav, label: r.name, icon: r.deviceClass === 'tv' ? 'tv' : 'speaker', active: r.power === 'on' && (pl ? pl.state === 'playing' : true), online: true }); } }
  }
  return out;
}
