import { describe, expect, it } from 'vitest';
import { actionState, groupActions, groupResultText, houseActionable, houseStats, needsConfirm, sceneLastRun, scopeKey } from './actions';
import { emptyModel, type ModelData } from './model';
import type { Cover, Light, Lock, MediaRoom, Player, Scene } from './protocol';

const scene = (id: number, roomId: number, x: Partial<Scene> = {}): Scene => ({ id, name: 'S' + id, roomId, type: 'scene', active: false, ...x });
const light = (id: number, on: boolean, online = true): Light => ({ id, name: 'L' + id, roomId: 10, level: on ? 1 : 0, on, online });
const lock = (id: number, state: string, online = true): Lock => ({ id, name: 'K' + id, roomId: 10, online, state, canUnlock: false, needsPin: false, codeFormat: '', battery: null, changedBy: null });
const cover = (id: number, x: Partial<Cover> = {}): Cover => ({ id, name: 'C' + id, roomId: 10, online: true, deviceClass: 'shade', state: 'open', position: null, tilt: null, canOpen: true, canClose: true, canStop: true, canPosition: false, canTilt: false, guarded: false, canOpenAccess: false, needsPin: false, ...x });
const media = (id: number, x: Partial<MediaRoom> = {}) => ({ id, name: 'M' + id, roomId: 10, power: 'on', sourceId: 0, volume: 0, muted: false, volumeControl: 'none', canMute: false, sources: [], groupId: '', ...x }) as unknown as MediaRoom;
const house = (x: Partial<ModelData>): ModelData => ({ ...emptyModel(), loaded: true, ...x });

describe('groupActions', () => {
  const rooms = [{ id: 30, name: 'Study' }, { id: 1, name: 'Unassigned' }, { id: 20, name: 'attic' }, { id: 40, name: 'Empty' }];
  it('puts house-wide actions first, then rooms by name', () => {
    const g = groupActions({ rooms, scenes: [scene(1, 30), scene(2, 20), scene(3, 1), scene(4, 999)] });
    expect(g.map((x) => [x.name, x.items.map((s) => s.id)])).toEqual([['House', [3, 4]], ['attic', [2]], ['Study', [1]]]);
  });
  it('knows an Unassigned room by name too, and leaves out an empty House', () => {
    expect(groupActions({ rooms: [{ id: 7, name: 'Unassigned' }], scenes: [scene(1, 7)] }).map((x) => x.name)).toEqual(['House']);
    expect(groupActions({ rooms, scenes: [scene(1, 30)] }).map((x) => x.name)).toEqual(['Study']);
    expect(groupActions({ rooms, scenes: [] })).toEqual([]);
  });
});

describe('scene helpers', () => {
  it('asks to confirm marked actions and unlock scenes', () => {
    expect(needsConfirm(scene(1, 1))).toBe(false);
    expect(needsConfirm(scene(1, 1, { confirm: true }))).toBe(true);
    expect(needsConfirm(scene(1, 1, { type: 'Unlock' }))).toBe(true);
  });
  it('says what an action is or does', () => {
    expect(actionState(scene(1, 1, { type: 'script', running: true }))).toBe('Running');
    expect([scene(1, 1, { type: 'script' }), scene(1, 1, { type: 'button' }), scene(1, 1, { type: '' }), scene(1, 1, { active: true })].map(actionState)).toEqual(['Script', 'Button', 'Scene', 'Active']);
  });
});

describe('houseStats', () => {
  it('counts lights, locks and shades by the rules of the host', () => {
    const s = houseStats(house({
      lights: [light(1, true), light(2, false), light(3, true, false)],
      locks: [lock(1, 'locked'), lock(2, 'unlocked'), lock(3, 'jammed'), lock(4, 'locking'), lock(5, 'unlocked', false)],
      covers: [cover(1), cover(2, { guarded: true, deviceClass: 'garage' }), cover(3, { deviceClass: 'gate' }), cover(4, { online: false })],
    }));
    expect(s).toEqual({ lightsOnCount: 1, totalLights: 3, mediaOnCount: 0, unlockedCount: 2, totalLocks: 5, unguardedCoversCount: 1, canLockAll: true });
  });
  it('counts a speaker group once, and always-on speakers only while they play', () => {
    const player = (id: string, state: string) => ({ id, online: true, state }) as unknown as Player;
    const s = houseStats(house({
      media: [media(1, { groupId: 'g1' }), media(2, { groupId: 'g1' }), media(3), media(4, { power: 'off' }), media(5, { canPower: false, playerId: 'a' }), media(6, { canPower: false, playerId: 'b' })],
      players: [player('a', 'playing'), player('b', 'stopped')],
    }));
    expect(s.mediaOnCount).toBe(3);
  });
  it('has nothing to do in a quiet, locked house', () => {
    const s = houseStats(house({ lights: [light(1, false)], locks: [lock(1, 'locked')] }));
    expect(s.canLockAll).toBe(false);
    expect(houseActionable(s)).toBe(false);
    expect(houseActionable(houseStats(house({ covers: [cover(1)] })))).toBe(true);
  });
});

describe('sceneLastRun', () => {
  const now = 1_800_000_000_000, ago = (s: number) => sceneLastRun(now - s * 1000, now);
  it('is short and relative', () => {
    expect([0, 59, 60, 3599, 3600, 86399, 86400, 30 * 86400].map(ago)).toEqual(['just now', 'just now', '1m ago', '59m ago', '1h ago', '23h ago', '1d ago', '30d ago']);
  });
  it('is empty when unknown or too old, and allows for a small clock difference', () => {
    expect([undefined, 0, -5].map((t) => sceneLastRun(t, now))).toEqual(['', '', '']);
    expect(ago(30 * 86400 + 1)).toBe('');
    expect(ago(-60)).toBe('just now');
    expect(ago(-61)).toBe('');
  });
});

describe('group results', () => {
  const failed = ['A', 'B', 'C'].map((name, id) => ({ k: 'light', id, name }));
  it('names what failed', () => {
    expect(groupResultText('lightsOff', { total: 4, ok: 4, failed: [] })).toBe('Lights off');
    expect(groupResultText('lockAll', { total: 0, ok: 0, failed: [] })).toBe('Nothing to change');
    expect(groupResultText('lightsOff', { total: 4, ok: 3, failed: failed.slice(0, 1) })).toBe('3 of 4 done. Failed: A');
    expect(groupResultText('lightsOff', { total: 4, ok: 1, failed })).toBe('1 of 4 done. Failed: A, B and 1 more');
  });
  it('gives the same key for the same rooms', () => {
    expect(scopeKey({ all: true })).toBe('all');
    expect(scopeKey({ roomIds: [20, 3] })).toBe(scopeKey({ roomIds: [3, 20] }));
  });
});
