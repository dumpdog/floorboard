/**
 * Audio zones and groups (STATE-BUS v1.6, v1.14). Two kinds of grouping:
 * - source based (Crestron): a zone is a media room that has a source linked to the player; the group is the zones that are on and play it.
 * - peer to peer (Home Assistant speakers with canGroup): the zones are all groupable speakers; the group is the player's own speaker and those sharing its groupId.
 */
import type { MediaRoom, MediaSource } from './protocol';

export interface Zone { m: MediaRoom; src?: MediaSource; peer?: boolean; primaryId?: number; primaryGroupId?: string }
export type ZoneState = 'in' | 'other' | 'off';

/** Rooms that can play the player: those with a source linked to it, else (when the player is a groupable speaker) every groupable speaker. */
export function zonesFor(media: MediaRoom[], playerId: string): Zone[] {
  const out: Zone[] = [];
  for (const m of media) { const src = m.sources.find((s) => s.playerId === playerId); if (src) out.push({ m, src }); }
  if (out.length > 0) return out;
  const primary = media.find((m) => m.playerId === playerId && m.canGroup);
  const peers = media.filter((m) => m.canGroup);
  if (!primary || peers.length < 2) return [];
  return peers.map((m) => ({ m, peer: true, primaryId: primary.id, primaryGroupId: primary.groupId }));
}

/** in = playing this player (or grouped with its speaker); other = on with something else; off. */
export function zoneState(z: Zone, playerId: string): ZoneState {
  if (z.peer) {
    if (z.m.id === z.primaryId || (z.primaryGroupId && z.m.groupId === z.primaryGroupId)) return 'in';
    return z.m.groupId || (z.m.power === 'on' && z.m.sources.some((s) => s.id === z.m.sourceId)) ? 'other' : 'off';
  }
  if (z.m.power !== 'on') return 'off';
  return z.m.sources.find((s) => s.id === z.m.sourceId)?.playerId === playerId ? 'in' : 'other';
}

export const groupMembers = (zs: Zone[], playerId: string): Zone[] => zs.filter((z) => zoneState(z, playerId) === 'in');

/** Name of what a zone plays when it is on a different source ("TELUS TV"). */
export const otherSourceName = (z: Zone): string => z.m.sources.find((s) => s.id === z.m.sourceId)?.name ?? '';

export type ZoneOp = { op: 'join'; id: number; sourceId?: number; targetId?: number } | { op: 'leave'; id: number };

/**
 * Operations that turn the current group into `want` (a set of room ids). For source based zones a join prefers media.join (same source as an existing
 * member, so the host keeps the group together); without a member in the group, or when the room has no such source, it selects the room's own player source.
 * Peer speakers join the player's own speaker, or another remaining member when that one is being removed.
 */
export function planGroup(zs: Zone[], playerId: string, want: Set<number>): ZoneOp[] {
  const members = groupMembers(zs, playerId);
  const ops: ZoneOp[] = [];
  for (const z of members) if (!want.has(z.m.id)) ops.push({ op: 'leave', id: z.m.id });
  if (zs[0]?.peer) {
    const anchor = zs.find((z) => z.m.id === z.primaryId && want.has(z.m.id)) ?? members.find((z) => want.has(z.m.id));
    for (const z of zs) {
      if (anchor && want.has(z.m.id) && z.m.id !== anchor.m.id && zoneState(z, playerId) !== 'in') ops.push({ op: 'join', id: z.m.id, targetId: anchor.m.id });
    }
    return ops;
  }
  const anchor = members.find((z) => want.has(z.m.id));
  for (const z of zs) {
    if (!want.has(z.m.id) || zoneState(z, playerId) === 'in') continue;
    const target = anchor && z.m.sources.some((s) => s.id === anchor.m.sourceId) ? anchor : undefined;   // only a room that is already playing can be joined
    ops.push({ op: 'join', id: z.m.id, sourceId: target ? target.m.sourceId : z.src!.id, targetId: target?.m.id });
  }
  return ops;
}
