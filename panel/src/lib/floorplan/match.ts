import type { ModelData } from '../model';
import type { Cover, Lock } from '../protocol';
import type { DeviceMap, FloorPlanDoc, MatchedDevice, MatchedRoom, Opening, RoomMap, Warning } from './types';

export const norm = (s: string | undefined | null): string => (s ?? '').trim().toLowerCase().replace(/\s+/g, ' ');

export function matchRoom(rm: RoomMap, m: ModelData): number | null {
  if (!rm.roomName && rm.roomId === undefined) return null;   // plain labelled room
  if (rm.roomId !== undefined && m.rooms.some((r) => r.id === rm.roomId)) return rm.roomId;
  const n = norm(rm.roomName);
  return m.rooms.find((r) => norm(r.name) === n)?.id ?? null;
}

const roomIdByName = (m: ModelData, name: string | undefined): number | null | undefined =>
  name === undefined || name === '' ? undefined : (m.rooms.find((r) => norm(r.name) === norm(name))?.id ?? null);

/** Match a placed device: id override first (when it exists), then name (plus room name when given). */
export function matchDevice(d: DeviceMap, m: ModelData): { id: number | null; reason: string } {
  type Item = { id: number; name: string; roomId: number };
  let items: Item[];
  switch (d.kind) {
    case 'light': items = m.lights; break;
    case 'fan': items = m.fans; break;
    case 'scene': items = m.scenes; break;
    case 'media': items = m.media; break;
    case 'thermostat': items = m.thermostats; break;
    case 'shade': items = m.covers; break;
    case 'lock': items = m.locks; break;
  }
  if (d.id !== undefined && items.some((i) => i.id === d.id)) return { id: d.id, reason: '' };
  const n = norm(d.name);
  let found = items.filter((i) => norm(i.name) === n);
  if (found.length === 0) return { id: null, reason: 'no ' + d.kind + ' named "' + d.name + '" in the home system' };
  const rid = roomIdByName(m, d.room);
  if (rid === null) return { id: null, reason: 'room "' + d.room + '" not found in the home system' };
  if (rid !== undefined) {
    const inRoom = found.filter((i) => i.roomId === rid);
    if (inRoom.length === 0) return { id: null, reason: 'no ' + d.kind + ' "' + d.name + '" in room "' + d.room + '"' };
    found = inRoom;
  }
  return { id: found[0].id, reason: '' };
}

/** The linked item of an opening: the entity id when the bus reports one (and the opening names one), else the name, case-insensitively. */
function matchLink<T extends { name: string; entityId?: string }>(entity: string | undefined, name: string | undefined, items: T[]): T | undefined {
  const ent = norm(entity), n = norm(name);
  return (ent ? items.find((c) => norm(c.entityId) === ent) : undefined) ?? (n ? items.find((c) => norm(c.name) === n) : undefined);
}
export const matchCover = (o: Pick<Opening, 'cover' | 'coverEntity'>, covers: Cover[]): Cover | undefined => matchLink(o.coverEntity, o.cover, covers);
/** The door lock on an opening. A window has none, whatever the plan says. */
export const matchLock = (o: Pick<Opening, 'type' | 'lock' | 'lockEntity'>, locks: Lock[]): Lock | undefined => (o.type === 'window' ? undefined : matchLink(o.lockEntity, o.lock, locks));

/** Which controls a tap on an opening opens. With both a cover and a lock: the cover of a garage door (or window), the lock of any other door. */
export type OpeningTarget = { t: 'cover' | 'lock'; id: number };
export function openingTarget(o: Opening, m: Pick<ModelData, 'covers' | 'locks'>): OpeningTarget | null {
  const cover = matchCover(o, m.covers), lock = matchLock(o, m.locks);
  if (lock && (!cover || o.type !== 'door-garage')) return { t: 'lock', id: lock.id };
  return cover ? { t: 'cover', id: cover.id } : null;
}

export interface MatchResult { rooms: MatchedRoom[]; devices: MatchedDevice[]; warnings: Warning[] }

export function matchAll(doc: FloorPlanDoc, m: ModelData): MatchResult {
  const rooms = doc.rooms.map((map, index) => ({ index, map, roomId: matchRoom(map, m) }));
  const devices = doc.devices.map((map, index) => ({ index, map, ...matchDevice(map, m) }));
  const warnings: Warning[] = [];
  if (m.loaded) {
    for (const r of rooms) if (r.roomId === null && r.map.roomName) warnings.push({ kind: 'room', index: r.index, text: 'Room "' + r.map.roomName + '" (' + (r.map.svgId ?? 'polygon') + ') is not in the home system' });
    for (const d of devices) if (d.id === null) warnings.push({ kind: 'device', index: d.index, text: d.map.kind + ' "' + d.map.name + '": ' + d.reason });
  }
  return { rooms, devices, warnings };
}

/** Home system lights, fans, shades, locks, media rooms, scenes and thermostats that no placed device points at yet. */
export function unplaced(doc: FloorPlanDoc, m: ModelData, devices: MatchedDevice[]) {
  const used = (k: string) => new Set(devices.filter((d) => d.map.kind === k && d.id !== null).map((d) => d.id));
  const ul = used('light'), um = used('media'), us = used('scene'), ut = used('thermostat'), uf = used('fan'), uc = used('shade'), uk = used('lock');
  return {
    lights: m.lights.filter((l) => !ul.has(l.id)),
    fans: m.fans.filter((f) => !uf.has(f.id)),
    covers: m.covers.filter((c) => !uc.has(c.id)),
    locks: m.locks.filter((l) => !uk.has(l.id)),
    media: m.media.filter((x) => !um.has(x.id)),
    scenes: m.scenes.filter((s) => !us.has(s.id)),
    thermostats: m.thermostats.filter((t) => !ut.has(t.id)),
  };
}
