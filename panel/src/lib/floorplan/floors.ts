// Several floors: ordering, level labels, the swipe classifier, remembering the last floor and grouping rooms by floor.
// Pure functions (no DOM) so they are unit tested; the gestures and the indicator live in FloorPlanView / FloorIndicator.
import type { ModelData } from '../model';
import { fanLight } from '../model';
import type { Floor, FloorPlanDoc, MatchedDevice, MatchedRoom } from './types';

export type Dir = 'up' | 'down';

/** Floors from the lowest to the highest. Sorted by `level`; a floor without one takes its array position as its level, so a plan with no levels keeps its array order. Ties keep array order. */
export function orderFloors(floors: Floor[]): Floor[] {
  return floors.map((f, i) => ({ f, i, k: f.level ?? i })).sort((a, b) => a.k - b.k || a.i - b.i).map((x) => x.f);
}

/** The indicator label: `short` when set, else G (level 0), B (-1), B2 (-2) ..., the number for upper levels, else the first letter of the name. */
export function floorShort(f: Floor): string {
  const s = (f.short ?? '').trim().slice(0, 3);
  if (s) return s;
  if (typeof f.level === 'number') {
    if (f.level === 0) return 'G';
    if (f.level === -1) return 'B';
    if (f.level < 0) return 'B' + -f.level;
    return String(f.level);
  }
  return ((f.name || f.id).trim().charAt(0) || '?').toUpperCase();
}

/** The next floor up or down from `currentId` (null at the top or bottom: no wrap). */
export function neighbour(ordered: Floor[], currentId: string, dir: Dir): Floor | null {
  const i = ordered.findIndex((f) => f.id === currentId);
  if (i < 0) return null;
  return ordered[dir === 'up' ? i + 1 : i - 1] ?? null;
}

// ---- swipe between floors ----

export const SWIPE = {
  /** a slow drag must travel this far (px) */
  minDist: 60,
  /** a flick may be shorter ... */
  flickDist: 24,
  /** ... when it is at least this fast (px per ms) */
  flickSpeed: 0.5,
  /** |dy| must exceed ratio x |dx| */
  ratio: 1.5,
  /** the plan counts as fitted up to this scale; above it vertical drags pan */
  fitScale: 1.05,
} as const;

export interface SwipeSample {
  /** where the finger went down and where it came up, in px */
  start: { x: number; y: number }; end: { x: number; y: number };
  /** time between the two, in ms */
  ms: number;
  /** current zoom of the plan (1 = fitted) */
  scale: number;
  /** fingers that were down during the gesture */
  touches: number;
  /** the gesture started on a device button */
  onDevice: boolean;
}

/** Can this drag still become a floor swipe (used while the finger is moving, before the length is known)? */
export function swipeCandidate(s: Pick<SwipeSample, 'start' | 'end' | 'scale' | 'touches' | 'onDevice'>): boolean {
  if (s.touches !== 1 || s.onDevice || s.scale > SWIPE.fitScale) return false;
  const dx = Math.abs(s.end.x - s.start.x), dy = Math.abs(s.end.y - s.start.y);
  return dy > SWIPE.ratio * dx;
}

/** 'up' = the finger moved up (go one floor up), 'down' = it moved down, null = not a floor swipe. */
export function classifySwipe(s: SwipeSample): Dir | null {
  if (!swipeCandidate(s)) return null;
  const dy = s.end.y - s.start.y, ady = Math.abs(dy);
  const fast = s.ms > 0 && ady / s.ms >= SWIPE.flickSpeed;
  if (ady <= SWIPE.minDist && !(fast && ady >= SWIPE.flickDist)) return null;
  return dy < 0 ? 'up' : 'down';
}

/** Offset (px) the plan follows the finger while swiping: half the drag, up to 90, and a soft stop when there is no floor that way. */
export function swipeFollow(dy: number, canGo: boolean): number {
  const a = Math.abs(dy), sign = dy < 0 ? -1 : 1;
  return sign * (canGo ? Math.min(90, a * 0.5) : 36 * (1 - Math.exp(-a / 110)));
}

// ---- level indicator ----

export interface IndicatorItem { id: string; short: string; name: string; current: boolean; lit: boolean }

/** The indicator rows, highest level first. */
export function indicatorItems(floors: Floor[], currentId: string, lit: ReadonlySet<string>): IndicatorItem[] {
  return orderFloors(floors).reverse().map((f) => ({ id: f.id, short: floorShort(f), name: f.name, current: f.id === currentId, lit: lit.has(f.id) }));
}

/** Floors where a light is on: a placed light, or a light in a room drawn on that floor. */
export function litFloors(doc: FloorPlanDoc, rooms: MatchedRoom[], devices: MatchedDevice[], data: ModelData): Set<string> {
  const out = new Set<string>(), first = doc.floors[0]?.id ?? '';
  for (const d of devices) {
    if (d.map.kind !== 'light' || d.id === null) continue;
    if (data.lights.some((l) => l.id === d.id && l.online && l.on)) out.add(d.map.floorId || first);
  }
  for (const d of devices) {
    if (d.map.kind !== 'fan' || d.id === null) continue;
    const fan = data.fans.find((x) => x.id === d.id);
    const l = fan && fanLight(data, fan, d.map.light, d.map.room);
    if (l?.online && l.on) out.add(d.map.floorId || first);
  }
  for (const r of rooms) {
    if (r.roomId === null) continue;
    if (data.lights.some((l) => l.roomId === r.roomId && l.online && l.on)) out.add(r.map.floorId ?? first);
  }
  return out;
}

// ---- which floor to open, and remembering it ----

export const FLOOR_KEY = 'hp_floor';

/** One key per floor plan: its floor ids. */
export const planKey = (doc: FloorPlanDoc): string => doc.floors.map((f) => f.id).sort().join(',');

export function parseRemembered(raw: string | null | undefined): Record<string, string> {
  try {
    const o = JSON.parse(raw ?? '');
    if (!o || typeof o !== 'object' || Array.isArray(o)) return {};
    const out: Record<string, string> = {};
    for (const [k, v] of Object.entries(o as Record<string, unknown>)) if (typeof v === 'string') out[k] = v;
    return out;
  } catch { return {}; }
}

/** The stored JSON after remembering `floorId` for this plan (other plans are kept, at most 8). */
export function remember(raw: string | null | undefined, key: string, floorId: string): string {
  const o = parseRemembered(raw);
  delete o[key]; o[key] = floorId;
  const keys = Object.keys(o);
  for (const k of keys.slice(0, Math.max(0, keys.length - 8))) delete o[k];
  return JSON.stringify(o);
}

/** Deep link, then the remembered floor, then the ground floor (level 0), then the lowest. Ids that are not floors of this plan are ignored. */
export function pickFloor(doc: FloorPlanDoc, requested: string | undefined, remembered: string | undefined, current?: string): string {
  const has = (id: string | undefined): id is string => !!id && doc.floors.some((f) => f.id === id);
  if (has(requested)) return requested;
  if (has(current)) return current;
  if (has(remembered)) return remembered;
  return (doc.floors.find((f) => f.level === 0) ?? orderFloors(doc.floors)[0]).id;
}

// ---- rooms list grouped by floor ----

export interface FloorGroup<T> { id: string; name: string; items: T[] }

/**
 * Group room cards under floor headings, highest level first (same order as the indicator). A room belongs to the floor of the plan room that
 * matches it (the first one when it is drawn on several); rooms that are not on the plan go under "Other" at the end.
 * With one floor (or no plan) there is a single group with an empty name: no headings.
 */
export function groupRoomsByFloor<T extends { r: { id: number } }>(items: T[], doc: FloorPlanDoc | null, matched: MatchedRoom[]): FloorGroup<T>[] {
  if (!doc || doc.floors.length < 2) return [{ id: '', name: '', items }];
  const first = doc.floors[0].id, floorOf = new Map<number, string>();
  for (const m of matched) if (m.roomId !== null && !floorOf.has(m.roomId)) floorOf.set(m.roomId, m.map.floorId ?? first);
  const groups: FloorGroup<T>[] = orderFloors(doc.floors).reverse().map((f) => ({ id: f.id, name: f.name, items: [] }));
  const other: FloorGroup<T> = { id: '', name: 'Other', items: [] };
  for (const it of items) (groups.find((g) => g.id === floorOf.get(it.r.id)) ?? other).items.push(it);
  return [...groups, other].filter((g) => g.items.length > 0);
}
