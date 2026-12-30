// Scenes, scripts and buttons (STATE-BUS v1.21) and the whole-house actions (v1.22). Pure functions, unit tested.
import { linkedPlayerId, type ModelData } from './model';
import type { Cover, GroupAction, GroupResultMsg, GroupScope, Lock, MediaRoom, Room, Scene } from './protocol';

/** The room the host puts devices without an area in. */
export const UNASSIGNED_ROOM_ID = 1;

export interface ActionGroup { key: string; name: string; items: Scene[] }

/** Not tied to a room: in the host's "Unassigned" room, or in a room this panel does not know. */
export function isHouseWide(roomId: number, rooms: Room[]): boolean {
  const room = rooms.find((r) => r.id === roomId);
  return roomId === UNASSIGNED_ROOM_ID || !room || room.name === 'Unassigned';
}

/** Scenes and actions under headings: "House" first, then the rooms by name. Groups without items are left out. */
export function groupActions(m: Pick<ModelData, 'rooms' | 'scenes'>): ActionGroup[] {
  const house = m.scenes.filter((s) => isHouseWide(s.roomId, m.rooms));
  const rooms = m.rooms.filter((r) => !isHouseWide(r.id, m.rooms))
    .sort((a, b) => a.name.localeCompare(b.name, undefined, { sensitivity: 'base', numeric: true }))
    .map((r) => ({ key: 'r' + r.id, name: r.name, items: m.scenes.filter((s) => s.roomId === r.id) }));
  return [{ key: 'house', name: 'House', items: house }, ...rooms].filter((g) => g.items.length > 0);
}

/** The host refuses these without `confirm: true`. */
export function needsConfirm(s: Pick<Scene, 'confirm' | 'type'>): boolean { return !!s.confirm || s.type.toLowerCase() === 'unlock'; }

/** What a tile says under the name. */
export function actionState(s: Scene): string {
  if (s.running) return 'Running';
  if (s.active) return 'Active';
  return s.type === 'script' ? 'Script' : s.type === 'button' ? 'Button' : 'Scene';
}

/** When a scene last ran ("5m ago"); "" when unknown, over 30 days ago, or in the future by more than a small clock difference. */
export function sceneLastRun(lastTriggered?: number, now = Date.now()): string {
  if (!lastTriggered || lastTriggered <= 0) return '';
  const s = (now - lastTriggered) / 1000;
  if (s < -60 || s > 30 * 86400) return '';
  if (s < 60) return 'just now';
  return s < 3600 ? Math.floor(s / 60) + 'm ago' : s < 86400 ? Math.floor(s / 3600) + 'h ago' : Math.floor(s / 86400) + 'd ago';
}

export interface HouseStats { lightsOnCount: number; totalLights: number; mediaOnCount: number; unlockedCount: number; totalLocks: number; unguardedCoversCount: number; canLockAll: boolean }

const lockable = (l: Lock): boolean => l.online && l.state !== 'locked' && l.state !== 'locking';
/** A cover the whole-house shade buttons move: never a garage door, gate or door. */
export const houseWideShade = (c: Pick<Cover, 'guarded' | 'deviceClass'>): boolean => !c.guarded && !['garage', 'gate', 'door'].includes(c.deviceClass);
const isShade = (c: Cover): boolean => c.online && houseWideShade(c);

/** On, and worth switching off: a speaker without power control reports "on" all day, so it only counts while its player plays. */
function mediaOn(m: ModelData, r: MediaRoom): boolean {
  if (r.power !== 'on') return false;
  if (r.canPower !== false) return true;
  const id = linkedPlayerId(r);
  return !!id && m.players.some((p) => p.id === id && p.online && p.state === 'playing');
}

/** Counts for the whole-house buttons, by the same rules as the host's group.run. A speaker group counts once. */
export function houseStats(m: ModelData): HouseStats {
  const unlockedCount = m.locks.filter(lockable).length;
  return {
    lightsOnCount: m.lights.filter((l) => l.online && l.on).length,
    totalLights: m.lights.length,
    mediaOnCount: new Set(m.media.filter((r) => mediaOn(m, r)).map((r) => r.groupId || 'id' + r.id)).size,
    unlockedCount,
    totalLocks: m.locks.length,
    unguardedCoversCount: m.covers.filter(isShade).length,
    canLockAll: unlockedCount > 0,
  };
}

/** Does the whole-house bar have a button to show. */
export function houseActionable(s: HouseStats): boolean { return s.lightsOnCount > 0 || s.mediaOnCount > 0 || s.canLockAll || s.unguardedCoversCount > 0; }

/** Identifies a scope, so the result shows next to the button that was pressed. */
export function scopeKey(scope: GroupScope): string { return 'all' in scope ? 'all' : [...scope.roomIds].sort((a, b) => a - b).join(); }

const DONE: Record<GroupAction, string> = {
  lightsOff: 'Lights off', lightsOn: 'Lights on', lightsLevel: 'Lights set', shadesOpen: 'Shades opening', shadesClose: 'Shades closing', mediaOff: 'Media off', lockAll: 'Locked',
};

/** One line about a finished group action. */
export function groupResultText(action: GroupAction, r: Pick<GroupResultMsg, 'total' | 'ok' | 'failed'>): string {
  if (r.total === 0) return 'Nothing to change';
  if (r.failed.length === 0) return DONE[action];
  const names = r.failed.slice(0, 2).map((f) => f.name).join(', '), more = r.failed.length - 2;
  return `${r.ok} of ${r.total} done. Failed: ${names}${more > 0 ? ` and ${more} more` : ''}`;
}
