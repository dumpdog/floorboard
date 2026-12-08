import { describe, expect, it } from 'vitest';
import { groupMembers, planGroup, zonesFor, zoneState } from './zones';
import type { MediaRoom } from './protocol';

const room = (id: number, name: string, power: 'on' | 'off', sourceId: number, extra: Partial<MediaRoom> = {}): MediaRoom => ({
  id, roomId: id, name, power, sourceId, volume: 0, muted: false, volumeControl: 'none',
  sources: [{ id: 101, name: 'Jazz Mix', playerId: 'player-1' }, { id: id * 10, name: 'TV' }], ...extra });
const media = [room(1, 'Office', 'on', 101), room(2, 'Kitchen', 'off', 0), room(3, 'Bedroom', 'on', 30), room(4, 'Radio', 'on', 5, { sources: [{ id: 5, name: 'Kitchen' }] })];

describe('zones', () => {
  it('zones are rooms with a source linked to the player; state in / other / off', () => {
    const zs = zonesFor(media, 'player-1');
    expect(zs.map((z) => z.m.name)).toEqual(['Office', 'Kitchen', 'Bedroom']);
    expect(zs.map((z) => zoneState(z, 'player-1'))).toEqual(['in', 'off', 'other']);
    expect(groupMembers(zs, 'player-1').map((z) => z.m.id)).toEqual([1]);
  });
  it('plans joins to an existing member with media.join, leaves for the rest, nothing when unchanged', () => {
    const zs = zonesFor(media, 'player-1');
    expect(planGroup(zs, 'player-1', new Set([1]))).toEqual([]);
    expect(planGroup(zs, 'player-1', new Set([1, 2, 3]))).toEqual([
      { op: 'join', id: 2, sourceId: 101, targetId: 1 }, { op: 'join', id: 3, sourceId: 101, targetId: 1 }]);
    expect(planGroup(zs, 'player-1', new Set([2]))).toEqual([{ op: 'leave', id: 1 }, { op: 'join', id: 2, sourceId: 101, targetId: undefined }]);
    expect(planGroup(zs, 'player-1', new Set())).toEqual([{ op: 'leave', id: 1 }]);
  });
});
