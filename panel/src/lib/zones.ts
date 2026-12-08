/**
 * Audio zones and groups (STATE-BUS v1.6). A zone is a media room that has a source linked to a player; a group is the set of zones that are on
 * and play that player. The host puts `groupId` on every media room ("s" + source id while on, "" otherwise); the panel groups by player.
 */
import type { MediaRoom, MediaSource } from './protocol';

export interface Zone { m: MediaRoom; src: MediaSource }
export type ZoneState = 'in' | 'other' | 'off';

/** Rooms that can play the player (have a source linked to it). */
export function zonesFor(media: MediaRoom[], playerId: string): Zone[] {
  const out: Zone[] = [];
  for (const m of media) { const src = m.sources.find((s) => s.playerId === playerId); if (src) out.push({ m, src }); }
  return out;
}

/** in = on and playing this player; other = on with something else; off. */
export function zoneState(z: Zone, playerId: string): ZoneState {
  if (z.m.power !== 'on') return 'off';
  return z.m.sources.find((s) => s.id === z.m.sourceId)?.playerId === playerId ? 'in' : 'other';
}

export const groupMembers = (zs: Zone[], playerId: string): Zone[] => zs.filter((z) => zoneState(z, playerId) === 'in');

/** Name of what a zone plays when it is on a different source ("TELUS TV"). */
export const otherSourceName = (z: Zone): string => z.m.sources.find((s) => s.id === z.m.sourceId)?.name ?? '';

export type ZoneOp = { op: 'join'; id: number; sourceId: number; targetId?: number } | { op: 'leave'; id: number };

/**
 * Operations that turn the current group into `want` (a set of room ids). A join prefers media.join (same source as an existing member, so the
 * host keeps the group together); without a member in the group, or when the room has no such source, it selects the room's own player source.
 */
export function planGroup(zs: Zone[], playerId: string, want: Set<number>): ZoneOp[] {
  const members = groupMembers(zs, playerId);
  const ops: ZoneOp[] = [];
  for (const z of members) if (!want.has(z.m.id)) ops.push({ op: 'leave', id: z.m.id });
  const anchor = members.find((z) => want.has(z.m.id)) ?? undefined;
  for (const z of zs) {
    if (!want.has(z.m.id) || zoneState(z, playerId) === 'in') continue;
    const target = anchor && z.m.sources.some((s) => s.id === anchor.m.sourceId) ? anchor : undefined;   // only a room that is already playing can be joined
    ops.push({ op: 'join', id: z.m.id, sourceId: target ? target.m.sourceId : z.src.id, targetId: target?.m.id });
  }
  return ops;
}
