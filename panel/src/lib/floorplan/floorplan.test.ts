import shipped from '../../../public/floorplans/floorplan.json?raw';
import { describe, expect, it } from 'vitest';
import { emptyModel, type ModelData } from '../model';
import { matchAll, matchCover, matchDevice, matchRoom, unplaced } from './match';
import { lightGlow, lockLook, mediaIndicator, roomTint } from './style';
import type { Cover, Lock } from '../protocol';
import { clampView, contentToSvg, HOME, MAX_SCALE, pinch, toContent, zoomAt } from './panzoom';
import { addDevice, addStripPoint, assignRoom, deleteDevice, isStripDevice, loadLocal, moveDevice, moveDevicePoint, parseDoc, removeStripPoint, setDeviceIcon, stripPoints, saveLocal, serializeDoc, STORAGE_KEY } from './edit';
import type { FloorPlanDoc } from './types';

function model(): ModelData {
  const m = emptyModel(); m.loaded = true;
  m.rooms = [{ id: 1, name: 'Living Room' }, { id: 2, name: 'Test Devices' }, { id: 9, name: 'Whole House' }];
  m.lights = [
    { id: 10, name: 'Kitchen Ceiling', roomId: 2, level: 0.5, on: true, online: true },
    { id: 11, name: 'Lamp', roomId: 1, level: 0, on: false, online: true },
  ];
  m.scenes = [
    { id: 20, name: 'All On', type: 'Lighting', roomId: 9, active: false },
    { id: 21, name: 'All On', type: 'Lighting', roomId: 2, active: false },
  ];
  m.media = [{ id: 1, roomId: 1, name: 'Living Room', power: 'on', sourceId: 5, volume: 0.2, muted: false, volumeControl: 'discrete', sources: [{ id: 5, name: 'Plex', playerId: 'p1' }] }];
  return m;
}
const doc = (): FloorPlanDoc => ({
  version: 1, floors: [{ id: 'f1', name: 'Ground', svg: 'floorplans/a.svg', viewBox: '0 0 1000 640' }],
  rooms: [{ svgId: 'room-living', roomName: 'living room' }, { svgId: 'room-x', roomName: 'Nope' }],
  devices: [
    { kind: 'light', name: 'KITCHEN ceiling ', x: 10, y: 20, floorId: 'f1' },
    { kind: 'scene', name: 'All On', room: 'Test Devices', x: 1, y: 2, floorId: 'f1' },
    { kind: 'light', name: 'Gone', x: 1, y: 2, floorId: 'f1' },
    { kind: 'lock', name: 'Front', x: 1, y: 2, floorId: 'f1' },
  ],
});

describe('name matching', () => {
  it('matches rooms case-insensitively and by roomId override', () => {
    const m = model();
    expect(matchRoom({ svgId: 'a', roomName: ' living ROOM' }, m)).toBe(1);
    expect(matchRoom({ svgId: 'a', roomName: 'zzz', roomId: 2 }, m)).toBe(2);
    expect(matchRoom({ svgId: 'a', roomName: 'zzz', roomId: 77 }, m)).toBeNull();
  });
  it('survives an id rebuild: same names, new ids', () => {
    const m = model(); m.lights[0].id = 999;
    expect(matchDevice(doc().devices[0], m).id).toBe(999);
  });
  it('disambiguates same-named scenes by room', () => {
    expect(matchDevice(doc().devices[1], model()).id).toBe(21);
    expect(matchDevice({ kind: 'scene', name: 'All On', room: 'Nowhere', x: 0, y: 0, floorId: 'f1' }, model()).id).toBeNull();
  });
  it('id override wins when it exists', () => {
    expect(matchDevice({ kind: 'light', name: 'Kitchen Ceiling', id: 11, x: 0, y: 0, floorId: 'f1' }, model()).id).toBe(11);
  });
  it('reports unmatched entries as warnings, but not before the model loads', () => {
    const r = matchAll(doc(), model());
    expect(r.warnings.map((w) => w.kind + w.index)).toEqual(['room1', 'device2', 'device3']);
    expect(matchAll(doc(), emptyModel()).warnings).toEqual([]);
  });
  it('lists unplaced home system items', () => {
    const m = model(); const r = matchAll(doc(), m);
    const u = unplaced(doc(), m, r.devices);
    expect(u.lights.map((l) => l.id)).toEqual([11]);
    expect(u.scenes.map((s) => s.id)).toEqual([20]);
    expect(u.media.map((x) => x.id)).toEqual([1]);
  });
});

describe('thermostats on the plan', () => {
  it('matches a placed thermostat by name and lists the unplaced ones', () => {
    const m = emptyModel(); m.loaded = true;
    m.thermostats = [{ id: 5, name: 'Therm-A', roomId: 1, currentTemp: 69, setpoint: null, setpointHeat: 69, setpointCool: 76, mode: 'auto', availableModes: ['off'], units: 'F', step: 1, online: true },
      { id: 6, name: 'Therm-B', roomId: 1, currentTemp: 70, setpoint: null, setpointHeat: 70, setpointCool: 76, mode: 'auto', availableModes: ['off'], units: 'F', step: 1, online: true }];
    const d = { kind: 'thermostat' as const, name: 'therm-a', x: 1, y: 1, floorId: 'f' };
    expect(matchDevice(d, m)).toEqual({ id: 5, reason: '' });
    expect(matchDevice({ ...d, name: 'Nope' }, m).id).toBeNull();
    const fp = { version: 1 as const, floors: [], rooms: [], devices: [d] };
    expect(unplaced(fp, m, matchAll(fp, m).devices).thermostats.map((t) => t.id)).toEqual([6]);
  });
});

describe('state to style', () => {
  it('room tint scales with the max level and ignores off/offline lights', () => {
    expect(roomTint([])).toBe(0);
    expect(roomTint([{ on: false, level: 0, online: true }])).toBe(0);
    expect(roomTint([{ on: true, level: 1, online: false }])).toBe(0);
    expect(roomTint([{ on: true, level: 0.2, online: true }, { on: true, level: 1, online: true }])).toBeCloseTo(0.6);
    expect(roomTint([{ on: true, level: 0, online: true }])).toBeCloseTo(0.15);
  });
  it('light glow', () => {
    expect(lightGlow(undefined)).toBe(0);
    expect(lightGlow({ on: false, level: 0.5, online: true })).toBe(0);
    expect(lightGlow({ on: true, level: 1, online: true })).toBe(1);
    expect(lightGlow({ on: true, level: 0, online: true })).toBeCloseTo(0.3);
  });
  it('media indicator', () => {
    const m = model().media[0];
    expect(mediaIndicator(undefined, [])).toBe('off');
    expect(mediaIndicator({ ...m, power: 'off' }, [])).toBe('off');
    expect(mediaIndicator(m, [])).toBe('on');
    expect(mediaIndicator(m, [{ id: 'p1', state: 'paused' }])).toBe('on');
    expect(mediaIndicator(m, [{ id: 'p1', state: 'playing' }])).toBe('playing');
  });
});

describe('pan/zoom math', () => {
  const W = 1000, H = 600;
  it('clamps scale and keeps content covering the viewport', () => {
    expect(clampView({ s: 0.2, x: 50, y: 50 }, W, H)).toEqual(HOME);
    expect(clampView({ s: 99, x: 0, y: 0 }, W, H).s).toBe(MAX_SCALE);
    expect(clampView({ s: 2, x: -5000, y: 100 }, W, H)).toEqual({ s: 2, x: -1000, y: 0 });
  });
  it('zoomAt keeps the anchor point fixed', () => {
    const v = zoomAt(HOME, 400, 300, 2, W, H);
    expect(v.s).toBe(2);
    const before = toContent(HOME, 400, 300), after = toContent(v, 400, 300);
    expect(after.x).toBeCloseTo(before.x); expect(after.y).toBeCloseTo(before.y);
  });
  it('zooming out at 1 stays home', () => { expect(zoomAt(HOME, 10, 10, 0.5, W, H)).toEqual(HOME); });
  it('pinch scales with finger distance and follows the midpoint', () => {
    const v = pinch(HOME, { x: 500, y: 300 }, 100, { x: 500, y: 300 }, 300, W, H);
    expect(v.s).toBe(3);
    expect(toContent(v, 500, 300).x).toBeCloseTo(500);
    const moved = pinch(HOME, { x: 500, y: 300 }, 100, { x: 600, y: 300 }, 200, W, H);
    expect(toContent(moved, 600, 300).x).toBeCloseTo(500);
  });
  it('maps content to SVG units with meet fitting', () => {
    expect(contentToSvg({ x: 500, y: 300 }, 1000, 600, '0 0 1000 600')).toEqual({ x: 500, y: 300 });
    const p = contentToSvg({ x: 600, y: 300 }, 1200, 600, '0 0 1000 600');   // 100 px letterbox on each side
    expect(p.x).toBeCloseTo(500); expect(p.y).toBeCloseTo(300);
  });
});

describe('edit mode JSON round trip', () => {
  it('serialises and parses back to the same document', () => {
    const d = doc();
    expect(parseDoc(JSON.parse(serializeDoc(d)))).toEqual(d);
  });
  it('edits are immutable and round trip', () => {
    let d = doc();
    d = addDevice(d, { kind: 'light', name: 'Lamp', x: 5, y: 6, floorId: 'f1' });
    d = moveDevice(d, 4, 100.4, 200.6);
    expect(d.devices[4]).toMatchObject({ x: 100, y: 201 });
    d = assignRoom(d, 'f1', 'room-x', 'Test Devices');
    expect(d.rooms.filter((r) => r.svgId === 'room-x')).toHaveLength(1);
    expect(d.rooms.find((r) => r.svgId === 'room-x')?.roomName).toBe('Test Devices');
    d = deleteDevice(d, 0);
    expect(d.devices).toHaveLength(4);
    expect(parseDoc(JSON.parse(serializeDoc(d)))).toEqual(d);
    expect(doc().devices).toHaveLength(4);
  });
  it('rejects bad documents', () => {
    expect(() => parseDoc({})).toThrow();
    expect(() => parseDoc({ floors: [{ id: 'a', svg: 'x' }], devices: [{ kind: 'toaster', name: 'x' }] })).toThrow(/kind/);
  });
  it('localStorage persistence', () => {
    const store: Record<string, string> = {};
    const st = { getItem: (k: string) => store[k] ?? null, setItem: (k: string, v: string) => { store[k] = v; } };
    expect(loadLocal(st)).toBeNull();
    saveLocal(st, doc());
    expect(store[STORAGE_KEY]).toBeTruthy();
    expect(loadLocal(st)).toEqual(doc());
    store[STORAGE_KEY] = '{bad';
    expect(loadLocal(st)).toBeNull();
  });
});

describe('plain labelled rooms (no home system room)', () => {
  it('parses a room with only a label and gives it no match and no warning', () => {
    const d = parseDoc({ floors: [{ id: 'g', svg: 'a.svg' }], rooms: [{ svgId: 'room-yard', label: 'Yard' }, { svgId: 'room-x', roomName: 'Nope', label: 'X' }] });
    expect(d.rooms[0]).toEqual({ svgId: 'room-yard', label: 'Yard' });
    const r = matchAll(d, { ...emptyModel(), loaded: true });
    expect(r.rooms[0].roomId).toBeNull();
    expect(r.warnings.filter((w) => w.kind === 'room').map((w) => w.index)).toEqual([1]);
  });
  it('still rejects a room with neither roomName nor label', () => {
    expect(() => parseDoc({ floors: [{ id: 'g', svg: 'a.svg' }], rooms: [{ svgId: 'a' }] })).toThrow(/roomName or label/);
  });
  it('the shipped floorplan.json parses', () => {
    const d = parseDoc(JSON.parse(shipped));
    expect(d.rooms.map((r) => r.svgId)).toContain('room-bedroom');
    expect(d.rooms.find((r) => r.svgId === 'room-kitchen')?.roomName).toBe('Kitchen');
  });
});

import { planDeviceLabel } from './a11y';

describe('fans on the plan', () => {
  const m = emptyModel(); m.loaded = true;
  m.rooms = [{ id: 1, name: 'Den' }];
  m.lights = [{ id: 10, name: 'Fan Light', roomId: 1, level: 1, on: true, online: true, dimmable: false }];
  const fan = { id: 30, name: 'Ceiling Fan', roomId: 1, on: false, percentage: 0, percentageStep: 100 / 3, canSpeed: true, presetMode: '', presetModes: [], oscillating: null, direction: null, lightId: 10, online: true };
  m.fans = [fan, { ...fan, id: 31, name: 'Desk Fan', lightId: null, on: true, percentage: 67 }];
  const d = { kind: 'fan' as const, name: 'ceiling fan', x: 1, y: 1, floorId: 'f' };

  it('matches by name and lists the unplaced ones', () => {
    expect(matchDevice(d, m)).toEqual({ id: 30, reason: '' });
    expect(matchDevice({ ...d, name: 'Nope' }, m).id).toBeNull();
    const fp = { version: 1 as const, floors: [], rooms: [], devices: [d] };
    expect(unplaced(fp, m, matchAll(fp, m).devices).fans.map((f) => f.id)).toEqual([31]);
  });
  it('keeps the kind and the light override through parse', () => {
    const doc = parseDoc({ version: 1, floors: [{ id: 'f', name: 'F', svg: 'a.svg', viewBox: '0 0 1 1' }], rooms: [], devices: [{ ...d, light: 'Fan Light' }] });
    expect(doc.devices[0]).toMatchObject({ kind: 'fan', light: 'Fan Light' });
  });
  it('labels the fan and its light', () => {
    expect(planDeviceLabel({ id: 30, map: { ...d, name: 'Ceiling Fan' } }, m)).toBe('Ceiling Fan, fan off, light on');
    expect(planDeviceLabel({ id: 31, map: { ...d, name: 'Desk Fan' } }, m)).toBe('Desk Fan, fan Medium');
  });
});

describe('strip lights', () => {
  const one = (extra: object = {}): FloorPlanDoc => ({ ...doc(), devices: [{ kind: 'light', name: 'Cove', x: 100, y: 50, floorId: 'f1', ...extra }] });
  const dev = (d: FloorPlanDoc) => d.devices[0];

  it('keeps the strip fields through parseDoc and drops bad ones', () => {
    const good = { icon: 'strip', x2: 200, y2: 60, points: [[100, 50], [200, 50], [200, 90]] };
    expect(dev(parseDoc(one(good)))).toMatchObject(good);
    const bad = dev(parseDoc(one({ icon: 'neon', x2: 5, points: [[1, 2], [3, 'a']] })));
    expect(Object.keys(bad).sort()).toEqual(['floorId', 'kind', 'name', 'x', 'y']);
    expect(dev(parseDoc(one({ points: [[1, 2]] }))).points).toBeUndefined();
  });
  it('knows a strip and its points', () => {
    expect(isStripDevice(dev(one()))).toBe(false);
    expect(isStripDevice(dev(one({ x2: 1, y2: 2 })))).toBe(true);
    expect(isStripDevice(dev(one({ kind: 'fan', icon: 'strip' })))).toBe(false);
    expect(stripPoints(dev(one({ icon: 'strip' })))).toEqual([[100, 50], [190, 50]]);
    expect(stripPoints(dev(one({ x2: 120, y2: 80 })))).toEqual([[100, 50], [120, 80]]);
  });
  it('switches between a bulb and a strip', () => {
    const s = setDeviceIcon(one(), 0, 'strip');
    expect(dev(s)).toMatchObject({ icon: 'strip', x: 100, y: 50, points: [[55, 50], [145, 50]] });
    expect(dev(setDeviceIcon(s, 0, 'bulb'))).toEqual(dev(one()));
  });
  it('moves the whole strip with its anchor', () => {
    expect(dev(moveDevice(one({ points: [[100, 50], [200, 50]] }), 0, 110.4, 70))).toMatchObject({ x: 110, y: 70, points: [[110, 70], [210, 70]] });
    expect(dev(moveDevice(one({ x2: 200, y2: 50 }), 0, 90, 40))).toMatchObject({ x: 90, y: 40, x2: 190, y2: 40 });
  });
  it('moves one vertex and keeps the anchor on the first', () => {
    const s = moveDevicePoint(one({ x2: 200, y2: 50 }), 0, 0, 80.6, 40);
    expect(dev(s)).toMatchObject({ x: 81, y: 40, points: [[81, 40], [200, 50]] });
    expect(dev(s).x2).toBeUndefined();
    expect(dev(moveDevicePoint(s, 0, 9, 1, 1))).toEqual(dev(s));
  });
  it('adds and removes corners, never below two points', () => {
    const two = one({ points: [[100, 50], [200, 50]] });
    const three = addStripPoint(two, 0);
    expect(dev(three).points).toEqual([[100, 50], [150, 50], [200, 50]]);
    expect(dev(removeStripPoint(three, 0)).points).toEqual([[100, 50], [200, 50]]);
    expect(dev(removeStripPoint(three, 0, 0))).toMatchObject({ x: 150, points: [[150, 50], [200, 50]] });
    expect(removeStripPoint(two, 0).devices).toEqual(two.devices);
  });
});

describe('shades and locks on the plan', () => {
  const cover = (p: Partial<Cover> = {}): Cover => ({ id: 50, name: 'Test Shade', roomId: 1, online: true, deviceClass: 'shade', state: 'open', position: 75, tilt: null,
    canOpen: true, canClose: true, canStop: true, canPosition: true, canTilt: false, guarded: false, canOpenAccess: false, needsPin: false, entityId: 'cover.test_shade', ...p });
  const lock = (p: Partial<Lock> = {}): Lock => ({ id: 60, name: 'Front', roomId: 1, online: true, state: 'locked', canUnlock: true, needsPin: false, codeFormat: '', battery: null, changedBy: null, ...p });
  const home = () => { const m = model(); m.covers = [cover(), cover({ id: 51, name: 'Test Garage', deviceClass: 'garage', guarded: true, state: 'closed', position: 0, entityId: 'cover.test_garage' })]; m.locks = [lock(), lock({ id: 61, roomId: 2 })]; return m; };
  const at = { x: 1, y: 1, floorId: 'f1' };

  it('matches shades to covers and locks to locks, by name and room', () => {
    expect(matchDevice({ kind: 'shade', name: 'test GARAGE', ...at }, home())).toEqual({ id: 51, reason: '' });
    expect(matchDevice({ kind: 'lock', name: 'Front', ...at }, home()).id).toBe(60);
    expect(matchDevice({ kind: 'lock', name: 'Front', room: 'Test Devices', ...at }, home()).id).toBe(61);
    expect(matchDevice({ kind: 'shade', name: 'Front', ...at }, home())).toEqual({ id: null, reason: 'no shade named "Front" in the home system' });
  });
  it('lists the unplaced ones and keeps placed ones through save and load', () => {
    const d = addDevice(addDevice(doc(), { kind: 'shade', name: 'Test Shade', ...at }), { kind: 'lock', name: 'Front', room: 'Living Room', ...at });
    const back = parseDoc(JSON.parse(serializeDoc(d))); expect(back).toEqual(d);
    const u = unplaced(back, home(), matchAll(back, home()).devices);
    expect(u.covers.map((c) => c.id)).toEqual([51]); expect(u.locks.map((l) => l.id)).toEqual([61]);
  });
  it('names the state for screen readers', () => {
    const say = (kind: 'shade' | 'lock', id: number | null, m = home()) => planDeviceLabel({ id, map: { kind, name: 'X', ...at } }, m);
    expect(say('shade', 50)).toBe('X, open 75%'); expect(say('shade', 51)).toBe('X, closed'); expect(say('shade', null)).toBe('X, not found');
    expect(say('lock', 60)).toBe('X, locked');
    const m = home(); m.locks[0].state = 'jammed'; m.locks[1].online = false; m.covers[0].state = 'closing';
    expect(say('lock', 60, m)).toBe('X, jammed'); expect(say('lock', 61, m)).toBe('X, offline'); expect(say('shade', 50, m)).toBe('X, closing');
  });
  it('shows a lock as locked only when it is', () => {
    expect(['locked', 'unlocked', 'locking', 'unlocking', 'open', 'opening', 'jammed', 'unknown', 'odd'].map((state) => lockLook({ online: true, state })))
      .toEqual(['locked', 'unlocked', 'unlocked', 'unlocked', 'unlocked', 'unlocked', 'jammed', 'unknown', 'unknown']);
    expect(lockLook({ online: false, state: 'locked' })).toBe('unknown'); expect(lockLook(undefined)).toBe('unknown');
  });
  it('finds the cover of an opening: entity id first, then the name', () => {
    const cs = home().covers;
    expect(matchCover({ coverEntity: 'cover.test_garage', cover: 'Test Shade' }, cs)?.id).toBe(51);
    expect(matchCover({ coverEntity: 'cover.gone', cover: ' test shade' }, cs)?.id).toBe(50);
    expect(matchCover({ coverEntity: 'cover.gone' }, cs)).toBeUndefined(); expect(matchCover({}, cs)).toBeUndefined();
    expect(matchCover({ coverEntity: 'cover.x' }, [cover({ entityId: undefined })])).toBeUndefined();
  });
});
