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

describe('peer to peer speaker zones (Home Assistant canGroup)', () => {
  const spk = (id: number, extra: Partial<MediaRoom> = {}): MediaRoom =>
    room(id, 'Speaker ' + id, 'on', 0, { sources: [], canGroup: true, canPower: false, playerId: 'ha-' + id, groupId: '', ...extra });
  const tv = room(9, 'TV', 'on', 0, { sources: [], canGroup: false, playerId: 'ha-tv' });

  it('zones are all groupable speakers; the player\'s own is in, its group is in, another group is other', () => {
    const list = [spk(1, { groupId: 'g1' }), spk(2, { groupId: 'g1' }), spk(3, { groupId: 'g7' }), spk(4), tv];
    const zs = zonesFor(list, 'ha-1');
    expect(zs.map((z) => [z.m.id, z.peer, z.primaryId, z.primaryGroupId])).toEqual([1, 2, 3, 4].map((id) => [id, true, 1, 'g1']));
    expect(zs.map((z) => zoneState(z, 'ha-1'))).toEqual(['in', 'in', 'other', 'off']);
    expect(groupMembers(zs, 'ha-1').map((z) => z.m.id)).toEqual([1, 2]);
  });
  it('an ungrouped speaker playing its own source is other', () => {
    const zs = zonesFor([spk(1), spk(2, { sourceId: 5, sources: [{ id: 5, name: 'Line-in' }] })], 'ha-1');
    expect(zs.map((z) => zoneState(z, 'ha-1'))).toEqual(['in', 'other']);
  });
  it('a single groupable speaker, or a player that is not one, has no zones', () => {
    expect(zonesFor([spk(1), tv], 'ha-1')).toEqual([]);
    expect(zonesFor([spk(1), spk(2), tv], 'ha-tv')).toEqual([]);
  });
  it('plans joins to the player\'s speaker and leaves for unticked members', () => {
    const zs = zonesFor([spk(1), spk(2), spk(3)], 'ha-1');
    expect(planGroup(zs, 'ha-1', new Set([1]))).toEqual([]);
    expect(planGroup(zs, 'ha-1', new Set([1, 2, 3]))).toEqual([{ op: 'join', id: 2, targetId: 1 }, { op: 'join', id: 3, targetId: 1 }]);
    const grouped = zonesFor([spk(1, { groupId: 'g1' }), spk(2, { groupId: 'g1' }), spk(3)], 'ha-1');
    expect(planGroup(grouped, 'ha-1', new Set([1]))).toEqual([{ op: 'leave', id: 2 }]);
    expect(planGroup(grouped, 'ha-1', new Set([2, 3]))).toEqual([{ op: 'leave', id: 1 }, { op: 'join', id: 3, targetId: 2 }]);
  });
  it('source linked rooms win over peer grouping', () => {
    const zs = zonesFor([...media, spk(8, { playerId: 'player-1' }), spk(9)], 'player-1');
    expect(zs.map((z) => z.m.id)).toEqual([1, 2, 3]);
    expect(zs.every((z) => !z.peer && z.src?.id === 101)).toBe(true);
  });
});
