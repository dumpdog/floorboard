import { houseWideShade } from './actions';
import { coverIcon, coverStateText, isCoverOpen } from './covers';
import { lockIcon, lockStateLabel, lockTone } from './locks';
import { climateActionLabel, climateActiveKind, fanStateText, fmtTemp, roomLights, type ModelData } from './model';
import type { GroupAction } from './protocol';

const ID_KINDS = ['scene', 'light', 'roomoff', 'media', 'fan', 'cover', 'lock', 'thermostat', 'switch'] as const;
type IdKind = (typeof ID_KINDS)[number];
export type FavKind = IdKind | 'house';
/** The whole-house actions that can be pinned. All of them are safe on one tap: no unlocking, no "all lights on", and the host never moves garage doors with the shades. */
export const HOUSE_ACTIONS = ['lightsOff', 'mediaOff', 'lockAll', 'shadesOpen', 'shadesClose'] as const satisfies readonly GroupAction[];
export type HouseAction = (typeof HOUSE_ACTIONS)[number];

/** Quick actions the user pins to the top or bottom bar. `id` is the entity's id, or a room id for `roomoff` ("all lights off"); `house` acts on the whole home. */
export type Favourite = { k: IdKind; id: number } | { k: 'house'; action: HouseAction };

/** localStorage key (per device): a JSON array such as `[{"k":"scene","id":12},{"k":"house","action":"lightsOff"}]`, in display order. */
export const FAVOURITES_KEY = 'fb_favourites';
export const MAX_FAVOURITES = 12;

/** Identifies a favourite: the same id of another kind is a different one. */
export const favKey = (f: Favourite): string => f.k + ':' + (f.k === 'house' ? f.action : f.id);
export const sameFav = (a: Favourite, b: Favourite): boolean => favKey(a) === favKey(b);
/** Only the fields that are stored. */
const bare = (f: Favourite): Favourite => (f.k === 'house' ? { k: 'house', action: f.action } : { k: f.k, id: f.id });

/** One stored item, or null when its kind is unknown (written by a newer panel) or its shape is wrong. */
function parseItem(x: unknown): Favourite | null {
  if (!x || typeof x !== 'object') return null;
  const o = x as Record<string, unknown>;
  if (o.k === 'house') return HOUSE_ACTIONS.includes(o.action as HouseAction) ? { k: 'house', action: o.action as HouseAction } : null;
  return ID_KINDS.includes(o.k as IdKind) && typeof o.id === 'number' && Number.isFinite(o.id) ? { k: o.k as IdKind, id: o.id } : null;
}

/** Reads the stored list; wrong shapes, unknown kinds and duplicates are skipped one by one, the rest keeps its order. */
export function parseFavourites(raw: string | null | undefined): Favourite[] {
  if (!raw) return [];
  try {
    const a = JSON.parse(raw) as unknown;
    if (!Array.isArray(a)) return [];
    let out: Favourite[] = [];
    for (const x of a) { const f = parseItem(x); if (f) out = addFavourite(out, f); }
    return out;
  } catch { return []; }
}
export const serialiseFavourites = (list: Favourite[]): string => JSON.stringify(list.map(bare));

export const isFavourite = (list: Favourite[], f: Favourite): boolean => list.some((x) => sameFav(x, f));
/** Appends (no duplicates, at most MAX_FAVOURITES). */
export function addFavourite(list: Favourite[], f: Favourite): Favourite[] { return isFavourite(list, f) || list.length >= MAX_FAVOURITES ? list : [...list, bare(f)]; }
export const removeFavourite = (list: Favourite[], f: Favourite): Favourite[] => list.filter((x) => !sameFav(x, f));
export const toggleFavourite = (list: Favourite[], f: Favourite): Favourite[] => (isFavourite(list, f) ? removeFavourite(list, f) : addFavourite(list, f));
/** Moves the item one place earlier (-1) or later (+1); no change at the ends. */
export function moveFavourite(list: Favourite[], f: Favourite, dir: -1 | 1): Favourite[] {
  const i = list.findIndex((x) => sameFav(x, f)), j = i + dir;
  if (i < 0 || j < 0 || j >= list.length) return list;
  const out = list.slice(); [out[i], out[j]] = [out[j], out[i]]; return out;
}

/** What a tap does: `toggle` switches something with an on state, `run` starts an action, `popup` only opens the controls (locks, shades and garage doors, thermostats). */
export type FavTap = 'toggle' | 'run' | 'popup';
export interface ResolvedFavourite {
  fav: Favourite; label: string; icon: string; active: boolean; online: boolean; tap: FavTap;
  /** Second line of the chip: "Locked", "Open 50%", "21°C · Heating"; '' when the kind has none. */
  state: string;
  /** Warns about a door that is not locked, or jammed. */
  tone?: 'warn' | 'bad';
}

/** The player that a media room's play/pause drives: its own (v1.14), else the one its current source is linked to, else the first linked source. */
export function mediaRoomPlayerId(m: ModelData, mediaRoomId: number): string {
  const r = m.media.find((x) => x.id === mediaRoomId);
  if (!r) return '';
  return r.playerId || (r.sources.find((s) => s.id === r.sourceId)?.playerId ?? r.sources.find((s) => s.playerId)?.playerId ?? '');
}

const HOUSE: Record<HouseAction, { label: string; icon: string; targets: (m: ModelData) => { online?: boolean }[] }> = {
  lightsOff: { label: 'All lights off', icon: 'bulb', targets: (m) => m.lights },
  mediaOff: { label: 'All media off', icon: 'speaker', targets: (m) => m.media.map(() => ({ online: true })) },
  lockAll: { label: 'Lock all doors', icon: 'lock', targets: (m) => m.locks },
  shadesOpen: { label: 'Open all shades', icon: 'shade', targets: (m) => m.covers.filter(houseWideShade) },
  shadesClose: { label: 'Close all shades', icon: 'shade', targets: (m) => m.covers.filter(houseWideShade) },
};
export const houseActionLabel = (a: HouseAction): string => HOUSE[a].label;
/** The whole-house actions that have something to act on in this home. */
export const houseActionsFor = (m: ModelData): HouseAction[] => HOUSE_ACTIONS.filter((a) => HOUSE[a].targets(m).length > 0);

function resolveOne(fav: Favourite, m: ModelData): Omit<ResolvedFavourite, 'fav'> | null {
  if (fav.k === 'house') {
    const h = HOUSE[fav.action], targets = h.targets(m);
    return targets.length === 0 ? null : { label: h.label, icon: h.icon, active: false, online: targets.some((t) => t.online !== false), tap: 'run', state: '' };
  }
  const find = <T extends { id: number }>(list: T[]): T | undefined => list.find((x) => x.id === fav.id);
  switch (fav.k) {
    case 'scene': { const s = find(m.scenes); return s ? { label: s.name, icon: 'scene', active: s.active, online: true, tap: 'toggle', state: '' } : null; }
    case 'light': { const l = find(m.lights); return l ? { label: l.name, icon: 'bulb', active: l.online && l.on, online: l.online, tap: 'toggle', state: '' } : null; }
    case 'roomoff': { const r = find(m.rooms); return r ? { label: r.name + ' off', icon: 'power', active: false, online: roomLights(m, r.id).length > 0, tap: 'run', state: '' } : null; }
    case 'media': {
      const r = find(m.media); if (!r) return null;
      const pid = mediaRoomPlayerId(m, r.id), pl = pid ? m.players.find((p) => p.id === pid) : undefined;
      return { label: r.name, icon: r.deviceClass === 'tv' ? 'tv' : 'speaker', active: r.power === 'on' && (pl ? pl.state === 'playing' : true), online: true, tap: 'toggle', state: '' };
    }
    case 'fan': { const f = find(m.fans); return f ? { label: f.name, icon: 'fan', active: f.online && f.on, online: f.online, tap: f.online ? 'toggle' : 'popup', state: fanStateText(f) } : null; }
    case 'switch': { const s = find(m.switches); return s ? { label: s.name, icon: 'plug', active: s.online && s.on, online: s.online, tap: 'toggle', state: !s.online ? 'Offline' : s.on ? 'On' : 'Off' } : null; }
    case 'cover': { const c = find(m.covers); return c ? { label: c.name, icon: coverIcon(c), active: isCoverOpen(c), online: c.online, tap: 'popup', state: coverStateText(c) } : null; }
    case 'lock': {
      const l = find(m.locks); if (!l) return null;
      const tone = lockTone(l);
      return { label: l.name, icon: lockIcon(l), active: false, online: l.online, tap: 'popup', state: lockStateLabel(l), ...(tone === 'warn' || tone === 'bad' ? { tone } : {}) };
    }
    case 'thermostat': {
      const t = find(m.thermostats); if (!t) return null;
      const kind = climateActiveKind(t);
      return { label: t.name, icon: 'thermo', active: kind === 'heating' || kind === 'cooling', online: t.online, tap: 'popup', state: !t.online ? 'Offline' : [fmtTemp(t.currentTemp, t.units), climateActionLabel(t)].filter(Boolean).join(' · ') };
    }
  }
}

/** Label, icon and state of each favourite from the live model. Favourites whose device, scene or room no longer exists are left out (but stay stored). */
export function resolveFavourites(list: Favourite[], m: ModelData): ResolvedFavourite[] {
  return list.flatMap((fav) => { const r = resolveOne(fav, m); return r ? [{ fav, ...r }] : []; });
}
