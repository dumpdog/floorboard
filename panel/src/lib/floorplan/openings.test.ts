import { describe, expect, it } from 'vitest';
import { linkOpening, parseDoc, serializeDoc } from './edit';
import { matchLock, openingTarget } from './match';
import {
  agoText, angleFromHandle, anyArmed, clampLength, defaultLength, endpoints, hitRect, matchSensor, motionRoomIds, moveTo, newOpening, normAngle, openingBounds,
  openingClasses, openingShapes, openingState, openingStateWithCover, openingTransform, parsePoints, placedRooms, pointInPolygon, resizeFromEnd, roomAtPoint, rotateHandle, rotated,
  shapePolygon, snapAngle, snapAngleSoft, snapToWall, stateWord, unitOf, unplacedSensors, wallAngle, roomPolygons, type RoomPoly,
} from './openings';
import type { MatchedRoom, Opening } from './types';
import type { Cover, Lock, SecuritySensor } from '../protocol';

const op = (p: Partial<Opening> = {}): Opening => ({ id: 'o1', type: 'window', floorId: 'g', x: 100, y: 100, angle: 0, length: 80, ...p });
const sen = (p: Partial<SecuritySensor> = {}): SecuritySensor => ({ id: 1, name: 'Hall Window', roomId: 2, online: true, class: 'window', on: false, ...p });
const close = (a: number, b: number) => expect(a).toBeCloseTo(b, 5);

describe('geometry', () => {
  it('endpoints lie along the wall, half a length either side of the centre', () => {
    const [a, b] = endpoints(op({ x: 100, y: 50, angle: 0, length: 80 }));
    expect(a).toEqual({ x: 60, y: 50 }); expect(b).toEqual({ x: 140, y: 50 });
    const [c, d] = endpoints(op({ x: 100, y: 50, angle: 90, length: 60 }));
    close(c.x, 100); close(c.y, 20); close(d.x, 100); close(d.y, 80);
  });
  it('normAngle folds into 0..360', () => { expect(normAngle(-90)).toBe(270); expect(normAngle(450)).toBe(90); expect(normAngle(360)).toBe(0); expect(normAngle(-0.001)).toBe(0); });
  it('rotated adds degrees clockwise and wraps', () => { expect(rotated(op({ angle: 270 }), 90).angle).toBe(0); expect(rotated(op({ angle: 0 }), -15).angle).toBe(345); });
  it('snapAngle rounds to the step; the soft snap only near a multiple', () => {
    expect(snapAngle(44)).toBe(0); expect(snapAngle(46)).toBe(90); expect(snapAngle(200)).toBe(180); expect(snapAngle(359)).toBe(0); expect(snapAngle(37, 15)).toBe(30);
    expect(snapAngleSoft(86)).toBe(90); expect(snapAngleSoft(100)).toBe(100); expect(snapAngleSoft(357)).toBe(0); expect(snapAngleSoft(20)).toBe(20);
  });
  it('wallAngle ignores the direction of the wall', () => { expect(wallAngle({ x: 0, y: 0 }, { x: 10, y: 0 })).toBe(0); expect(wallAngle({ x: 10, y: 0 }, { x: 0, y: 0 })).toBe(0); expect(wallAngle({ x: 0, y: 0 }, { x: 0, y: -5 })).toBe(90); });

  it('limits and defaults follow the type and the plan unit', () => {
    expect(defaultLength('door-garage')).toBeCloseTo(defaultLength('door-exterior') * 2.5, -1);
    expect(defaultLength('door-bifold')).toBe(60);
    expect(defaultLength('door-bifold', 2)).toBe(120);
    expect(defaultLength('window', 2)).toBe(160);
    expect(clampLength('window', 5)).toBe(24); expect(clampLength('window', 9999)).toBe(400); expect(clampLength('window', 133.37)).toBe(133.4);
    expect(clampLength('door-bifold', 10)).toBe(30); expect(clampLength('door-bifold', 500)).toBe(160); expect(clampLength('door-bifold', 75)).toBe(75);
    expect(clampLength('door-garage', 10)).toBe(100); expect(clampLength('window', NaN)).toBe(80);
    expect(unitOf(2000)).toBe(2); expect(unitOf(0)).toBe(1);
  });

  it('resizing an end keeps the opposite end fixed and moves the centre', () => {
    const o = op({ x: 100, y: 100, angle: 0, length: 80 });   // 60..140
    const r = resizeFromEnd(o, 'b', { x: 200, y: 130 });       // pointer is off the axis: only the x counts
    expect(r.length).toBe(140); expect(r.x).toBe(130); expect(r.y).toBe(100);
    const l = resizeFromEnd(o, 'a', { x: 20, y: 100 });
    expect(l.length).toBe(120); expect(l.x).toBe(80);
    const [a, b] = endpoints({ ...o, ...l }); expect(b.x).toBeCloseTo(140, 5); expect(a.x).toBeCloseTo(20, 5);
  });
  it('resizing clamps to the type limits and works on a rotated opening', () => {
    expect(resizeFromEnd(op(), 'b', { x: 61, y: 100 }).length).toBe(24);
    expect(resizeFromEnd(op(), 'b', { x: 5000, y: 100 }).length).toBe(400);
    const v = resizeFromEnd(op({ angle: 90 }), 'b', { x: 100, y: 190 });   // vertical: fixed end at y 60, pointer at y 190
    expect(v.length).toBe(130); close(v.x, 100); close(v.y, 125);
  });
  it('dragging past the fixed end clamps to the minimum instead of flipping', () => { expect(resizeFromEnd(op(), 'b', { x: 10, y: 100 }).length).toBe(24); });

  it('the rotate handle and its inverse agree, for both swing sides', () => {
    for (const flip of [false, true]) for (const angle of [0, 30, 90, 180, 270]) {
      const o = op({ angle, flip, x: 40, y: 70 });
      close(angleFromHandle(o, rotateHandle(o, 50)), angle);
    }
  });
  it('moveTo rounds and can clamp to a box', () => {
    expect(moveTo(op(), 10.26, 5.5).x).toBe(10.3);
    const m = moveTo(op(), -50, 9999, { x: 0, y: 0, w: 1000, h: 640 }); expect(m.x).toBe(0); expect(m.y).toBe(640);
  });
  it('snapToWall picks the nearest wall within the tolerance and takes its angle', () => {
    const walls: [{ x: number; y: number }, { x: number; y: number }][] = [[{ x: 0, y: 0 }, { x: 500, y: 0 }], [{ x: 500, y: 0 }, { x: 500, y: 300 }]];
    expect(snapToWall(op({ x: 200, y: 12 }), walls, 20)).toEqual({ x: 200, y: 0, angle: 0 });
    expect(snapToWall(op({ x: 490, y: 150 }), walls, 20)).toEqual({ x: 500, y: 150, angle: 90 });
    expect(snapToWall(op({ x: 200, y: 100 }), walls, 20)).toBeNull();
    expect(snapToWall(op({ x: 5, y: 5 }), [[{ x: 1, y: 1 }, { x: 1, y: 1 }]], 20)).toBeNull();
  });
  it('newOpening takes the default length and the first free id', () => {
    const a = newOpening('door-garage', 'g', 10, 20, ['o1', 'o3']); expect(a.id).toBe('o2'); expect(a.length).toBe(defaultLength('door-garage')); expect(a.angle).toBe(0);
    expect(newOpening('window', 'g', 1, 1, [], 2).length).toBe(160);
  });
  it('bounds include a door swing', () => {
    expect(openingBounds(op({ type: 'door-interior', length: 60 }))).toEqual({ x0: 40, y0: 40, x1: 160, y1: 160 });
    expect(openingBounds(op({ type: 'door-bifold', length: 60 }))).toEqual({ x0: 70, y0: 70, x1: 130, y1: 130 });
    expect(openingBounds(op({ type: 'window', length: 80 })).x0).toBe(60);
  });
  it('hitRect covers the bifold fold depth on the swing side and respects flip', () => {
    const pos = hitRect(op({ type: 'door-bifold', length: 60, flip: false }));
    const neg = hitRect(op({ type: 'door-bifold', length: 60, flip: true }));
    expect(pos).toEqual({ x: -30, y: -13, w: 60, h: 34 });
    expect(neg).toEqual({ x: -30, y: -21, w: 60, h: 34 });
    const tiny = hitRect(op({ type: 'door-bifold', length: 30, flip: false }));
    expect(tiny).toEqual({ x: -15, y: -13, w: 30, h: 26 });
  });
  it('transform string', () => { expect(openingTransform(op({ x: 10, y: 20.5, angle: 90 }))).toBe('translate(10 20.5) rotate(90)'); });
});

describe('drawing primitives', () => {
  const classes = (o: Partial<Opening>) => openingShapes(op(o)).map((s) => s.c);
  it('exterior and interior doors draw a gap, leaf and swing arc, with a slimmer interior gap', () => {
    expect(classes({ type: 'door-exterior' })).toEqual(['gap', 'leaf', 'arc']);
    expect(classes({ type: 'door-interior' })).toEqual(['gap', 'leaf', 'arc']);
    const rectH = (type: Opening['type']) => (openingShapes(op({ type })).find((s) => s.t === 'rect') as { h: number }).h;
    expect(rectH('door-interior')).toBeLessThan(rectH('door-exterior'));
    expect(rectH('door-interior')).toBeLessThan(rectH('window'));
  });
  it('a bifold door draws a slim gap and a V-shaped leaf that mirrors on flip', () => {
    expect(classes({ type: 'door-bifold' })).toEqual(['gap', 'leaf']);
    const leaf = (flip: boolean) => (openingShapes(op({ type: 'door-bifold', length: 60, flip })).find((s) => s.c === 'leaf') as { d: string }).d;
    expect(leaf(false)).toBe('M -30 0 L 0 21 L 30 0');
    expect(leaf(true)).toBe('M -30 0 L 0 -21 L 30 0');
  });
  it('a garage door is a panel cut into segments, more for a wider door', () => {
    const n = (len: number) => openingShapes(op({ type: 'door-garage', length: len })).filter((s) => s.c === 'seg').length;
    expect(n(150)).toBe(3); expect(n(300)).toBe(7);
  });
  it('a window is a frame with a centre pane line; a wide one gets mullions', () => {
    expect(classes({ type: 'window', length: 80 })).toEqual(['frame', 'pane']);
    expect(classes({ type: 'window', length: 200 })).toEqual(['frame', 'pane', 'pane', 'pane']);
  });
  it('the swing arc goes to the other side when flipped', () => {
    const arc = (flip: boolean) => (openingShapes(op({ type: 'door-exterior', length: 60, flip })).find((s) => s.t === 'path') as { d: string }).d;
    expect(arc(false)).toBe('M -30 60 A 60 60 0 0 0 30 0'); expect(arc(true)).toBe('M -30 -60 A 60 60 0 0 1 30 0');
  });
});

describe('state', () => {
  it('unlinked, closed, open, open while armed, offline', () => {
    const o = op({ sensor: 'Hall Window' });
    expect(openingState(op(), undefined, false)).toBe('unlinked');
    expect(openingState(o, sen(), false)).toBe('closed');
    expect(openingState(o, sen({ on: true }), false)).toBe('open');
    expect(openingState(o, sen({ on: true }), true)).toBe('armed-open');
    expect(openingState(o, sen({ online: false, on: true }), true)).toBe('offline');
    expect(openingState(o, undefined, false)).toBe('offline');   // named but not on the bus
    expect(openingState(o, sen(), true)).toBe('closed');         // closed stays calm even when armed
  });
  it('the Home plan only colours an open door or window', () => {
    expect(openingClasses('closed', 'home', false)).toBe('opn st-plain mode-home');
    expect(openingClasses('offline', 'home', false)).toBe('opn st-plain mode-home');
    expect(openingClasses('open', 'home', false)).toBe('opn st-open mode-home');
    expect(openingClasses('armed-open', 'home', false)).toBe('opn st-armed-open mode-home');
    expect(openingClasses('closed', 'security', true)).toBe('opn st-closed mode-security tap');
    expect(openingClasses('offline', 'security', true)).toBe('opn st-offline mode-security tap');
  });
  it('words', () => { expect(stateWord('open', op())).toBe('Open'); expect(stateWord('armed-open', op())).toBe('Open'); expect(stateWord('closed', op())).toBe('Closed'); expect(stateWord('offline', op())).toBe('Sensor offline'); });
  it('anyArmed: armed, alarming and entry delay count; disarmed and offline do not', () => {
    const a = (state: string, online = true) => ({ state, online });
    expect(anyArmed([a('disarmed')])).toBe(false); expect(anyArmed([a('armed_home')])).toBe(true); expect(anyArmed([a('triggered')])).toBe(true);
    expect(anyArmed([a('pending')])).toBe(true); expect(anyArmed([a('armed_away', false)])).toBe(false); expect(anyArmed([])).toBe(false);
    expect(anyArmed([a('disarmed'), a('armed_night')])).toBe(true);
  });
  it('agoText', () => {
    const now = 1_000_000_000_000;
    expect(agoText(0, now)).toBe(''); expect(agoText(now - 20_000, now)).toBe('just now'); expect(agoText(now - 5 * 60_000, now)).toBe('5 min ago');
    expect(agoText(now - 3 * 3600_000, now)).toBe('3 h ago'); expect(agoText(now - 2 * 86400_000, now)).toBe('2 d ago'); expect(agoText(now + 3600_000, now)).toBe('');
  });
});

describe('matching sensors', () => {
  const list = [sen({ id: 1, name: 'Front Door', entityId: 'binary_sensor.front_door' }), sen({ id: 2, name: 'Hall Window', entityId: 'binary_sensor.hall_window' }), sen({ id: 3, name: 'Hall Motion', class: 'motion' })];
  it('by name, case-insensitive and trimmed', () => { expect(matchSensor({ sensor: '  front   DOOR ' }, list)?.id).toBe(1); expect(matchSensor({ sensor: 'Nope' }, list)).toBeUndefined(); expect(matchSensor({}, list)).toBeUndefined(); });
  it('the entity id wins over the name', () => { expect(matchSensor({ sensor: 'Front Door', sensorEntity: 'BINARY_SENSOR.hall_window' }, list)?.id).toBe(2); });
  it('falls back to the name when the bus has no such entity id', () => { expect(matchSensor({ sensor: 'Front Door', sensorEntity: 'binary_sensor.gone' }, list)?.id).toBe(1); });
  it('an older host without entity ids still matches by name', () => { expect(matchSensor({ sensor: 'Hall Window', sensorEntity: 'binary_sensor.hall_window' }, [sen({ id: 9, name: 'Hall Window' })])?.id).toBe(9); });
  it('unplaced sensors are door/window sensors that no opening names', () => {
    expect(unplacedSensors([op({ sensor: 'Front Door' })], list).map((s) => s.id)).toEqual([2]);
    expect(unplacedSensors([], list).map((s) => s.id)).toEqual([1, 2]);
    expect(unplacedSensors([op({ sensorEntity: 'binary_sensor.hall_window' })], list).map((s) => s.id)).toEqual([1]);
  });
  it('motionRoomIds lists rooms with detected motion, skipping Unassigned and offline sensors', () => {
    const s = [sen({ class: 'motion', on: true, roomId: 5 }), sen({ id: 2, class: 'occupancy', on: true, roomId: 1 }), sen({ id: 3, class: 'motion', on: true, roomId: 6, online: false }), sen({ id: 4, class: 'door', on: true, roomId: 7 })];
    expect([...motionRoomIds(s, (r) => r === 1)]).toEqual([5]);
  });
});

describe('which room an opening sits in', () => {
  const sq = (x: number, y: number, w: number, h: number) => [{ x, y }, { x: x + w, y }, { x: x + w, y: y + h }, { x, y: y + h }];
  const rooms: RoomPoly[] = [{ index: 0, roomId: 1, name: 'Kitchen', poly: sq(0, 0, 200, 200) }, { index: 1, roomId: 2, name: 'Pantry', poly: sq(150, 0, 50, 50) }, { index: 2, roomId: null, name: 'Porch', poly: sq(300, 0, 100, 100) }];
  it('point in polygon', () => { expect(pointInPolygon({ x: 5, y: 5 }, sq(0, 0, 10, 10))).toBe(true); expect(pointInPolygon({ x: 15, y: 5 }, sq(0, 0, 10, 10))).toBe(false); });
  it('picks the room containing the point, the smallest when rooms nest', () => {
    expect(roomAtPoint({ x: 50, y: 50 }, rooms)?.name).toBe('Kitchen'); expect(roomAtPoint({ x: 170, y: 20 }, rooms)?.name).toBe('Pantry');
  });
  it('an opening on a wall just outside falls back to the nearest room, but not far away', () => {
    expect(roomAtPoint({ x: 350, y: 105 }, rooms)?.name).toBe('Porch'); expect(roomAtPoint({ x: 250, y: 500 }, rooms)).toBeNull(); expect(roomAtPoint({ x: 205, y: 100 }, rooms)?.name).toBe('Kitchen');
  });
  it('shape points from a rect, a polygon and a path', () => {
    expect(shapePolygon({ tag: 'rect', attrs: { x: '10', y: '20', width: '30', height: '40' } })).toEqual(sq(10, 20, 30, 40));
    expect(shapePolygon({ tag: 'rect', attrs: { width: '0', height: '5' } })).toBeNull();
    expect(shapePolygon({ tag: 'polygon', attrs: { points: '0,0 10,0 10,10' } })).toHaveLength(3);
    expect(parsePoints('0,0 10,0')).toBeNull();
    expect(shapePolygon({ tag: 'path', attrs: { d: 'M 0 0 H 100 V 50 H 0 Z' } })).toEqual([{ x: 0, y: 0 }, { x: 100, y: 0 }, { x: 100, y: 50 }, { x: 0, y: 50 }]);
    expect(shapePolygon({ tag: 'path', attrs: { d: 'M10 10 l20 0 l0 20 l-20 0 z' } })).toEqual([{ x: 10, y: 10 }, { x: 30, y: 10 }, { x: 30, y: 30 }, { x: 10, y: 30 }]);
    expect(shapePolygon({ tag: 'path', attrs: { d: 'M0 0 L1' } })).toBeNull();
  });
  it('roomPolygons reads polygon rooms without a DOM, and svgId rooms are skipped there', () => {
    const mr = (map: MatchedRoom['map'], index: number): MatchedRoom => ({ index, map, roomId: index + 1 });
    const out = roomPolygons('<svg/>', [mr({ floorId: 'g', polygon: '0,0 10,0 10,10 0,10', roomName: 'Den' }, 0), mr({ floorId: 'u', polygon: '0,0 5,0 5,5', roomName: 'Up' }, 1), mr({ floorId: 'g', svgId: 'room-x', roomName: 'X' }, 2)], 'g', 'g');
    expect(out.map((r) => r.name)).toEqual(['Den']); expect(out[0].roomId).toBe(1);
  });
  it('placedRooms names the plan room for sensors that are placed, per floor', () => {
    const sensors = [sen({ id: 1, name: 'A' }), sen({ id: 2, name: 'B' }), sen({ id: 3, name: 'C' })];
    const m = placedRooms([op({ id: 'a', sensor: 'A', x: 50, y: 50, floorId: 'g' }), op({ id: 'b', sensor: 'B', x: 50, y: 50, floorId: 'u' }), op({ id: 'c', sensor: 'C', x: 900, y: 900, floorId: 'g' })], sensors, { g: rooms, u: [{ index: 9, roomId: null, name: 'Loft', poly: sq(0, 0, 100, 100) }] }, 'g');
    expect(m.get(1)).toBe('Kitchen'); expect(m.get(2)).toBe('Loft'); expect(m.has(3)).toBe(false);
  });
});

describe('floorplan.json round trip', () => {
  const base = { version: 1, floors: [{ id: 'g', name: 'G', svg: 'floorplans/g.svg', viewBox: '0 0 1000 640' }], rooms: [], devices: [] };
  it('keeps openings through parse and serialize, and omits the key when there are none', () => {
    const o = { id: 'o1', type: 'door-exterior', floorId: 'g', x: 10, y: 20, angle: 90, length: 60, sensor: 'Front Door', sensorEntity: 'binary_sensor.front_door', label: 'Front', flip: true };
    const bf = { id: 'o2', type: 'door-bifold', floorId: 'g', x: 50, y: 60, angle: 0, length: 60, flip: true };
    const d = parseDoc({ ...base, openings: [o, bf] });
    expect(d.openings).toEqual([o, bf]);
    expect(JSON.parse(serializeDoc(d)).openings).toEqual([o, bf]);
    expect('openings' in parseDoc(base)).toBe(false);
  });
  it('defaults floor and angle, and rejects bad ones', () => {
    expect(parseDoc({ ...base, openings: [{ id: 'a', type: 'window', x: 1, y: 2, length: 5 }] }).openings?.[0]).toMatchObject({ floorId: 'g', angle: 0 });
    expect(() => parseDoc({ ...base, openings: [{ id: 'a', type: 'gate', x: 1, y: 2, length: 5 }] })).toThrow(/type/);
    expect(() => parseDoc({ ...base, openings: [{ id: 'a', type: 'window', x: 1, y: 2, length: 0 }] })).toThrow(/length/);
    expect(() => parseDoc({ ...base, openings: [{ type: 'window', x: 1, y: 2, length: 4 }] })).toThrow(/id/);
  });
});

describe('openings with a cover', () => {
  it('cover and coverEntity survive save and load, and older plans stay unchanged', () => {
    const raw = { version: 1, floors: [{ id: 'g', name: 'G', svg: 'floorplans/g.svg', viewBox: '0 0 10 10' }], rooms: [], devices: [],
      openings: [op({ type: 'door-garage', cover: 'Test Garage', coverEntity: 'cover.test_garage', sensor: 'Test Contact' }), op({ id: 'o2' })] };
    const back = parseDoc(JSON.parse(serializeDoc(parseDoc(raw)))); expect(back.openings).toEqual(raw.openings);
    expect('cover' in back.openings![1]).toBe(false); expect('coverEntity' in back.openings![1]).toBe(false);
  });
  it('a garage door is open when the cover or the sensor says so', () => {
    const g = (state: string, online = true) => ({ guarded: true, online, state }), o = op({ type: 'door-garage' });
    expect(openingStateWithCover(o, 'unlinked', g('closed'), false)).toBe('closed'); expect(openingStateWithCover(o, 'unlinked', g('opening'), false)).toBe('open');
    expect(openingStateWithCover(o, 'open', g('closed'), false)).toBe('open'); expect(openingStateWithCover(o, 'closed', g('open'), true)).toBe('armed-open');
    expect(openingStateWithCover(o, 'closed', g('open', false), false)).toBe('closed'); expect(openingStateWithCover(o, 'unlinked', g('unknown'), false)).toBe('unlinked');
    expect(openingStateWithCover(o, 'closed', undefined, false)).toBe('closed');
  });
  it('an open shade does not make its window look open', () => {
    expect(openingStateWithCover(op(), 'closed', { guarded: false, online: true, state: 'open' }, true)).toBe('closed');
  });
});

describe('openings with a lock', () => {
  const lock = (p: Partial<Lock> = {}): Lock => ({ id: 5, name: 'Test Lock', roomId: 1, online: true, state: 'locked', canUnlock: true, needsPin: false, codeFormat: '', battery: null, changedBy: null, entityId: 'lock.test', ...p });
  const cover = { id: 7, name: 'Test Garage', entityId: 'cover.test' } as Cover;
  const door = (p: Partial<Opening> = {}) => op({ type: 'door-exterior', ...p });
  const base = { version: 1 as const, floors: [{ id: 'g', name: 'G', svg: 'floorplans/g.svg', viewBox: '0 0 10 10' }], rooms: [], devices: [] };

  it('lock and lockEntity survive save and load, and older plans stay unchanged', () => {
    const raw = { ...base, openings: [door({ lock: 'Test Lock', lockEntity: 'lock.test' }), op({ id: 'o2' })] };
    const back = parseDoc(JSON.parse(serializeDoc(parseDoc(raw)))); expect(back.openings).toEqual(raw.openings);
    expect('lock' in back.openings![1]).toBe(false); expect('lockEntity' in back.openings![1]).toBe(false);
  });
  it('matches the entity id first, then the name; a window has no lock', () => {
    const locks = [lock({ id: 1, name: 'Renamed', entityId: 'lock.test' }), lock({ id: 2, entityId: 'lock.other' })];
    expect(matchLock(door({ lock: 'Test Lock', lockEntity: 'lock.test' }), locks)?.id).toBe(1);
    expect(matchLock(door({ lock: ' test  LOCK ' }), locks)?.id).toBe(2);
    expect(matchLock(door({ lock: 'Test Lock', lockEntity: 'lock.gone' }), locks)?.id).toBe(2);
    expect(matchLock(door({ lock: 'Test Lock', lockEntity: 'lock.test' }), [lock({ entityId: undefined })])?.id).toBe(5);   // older host
    expect(matchLock(door(), locks)).toBeUndefined(); expect(matchLock(op({ lock: 'Test Lock' }), locks)).toBeUndefined();
  });
  it('a tap opens the lock of a door, but the cover of a garage door that has both', () => {
    const m = { covers: [cover], locks: [lock()] }, both = { lock: 'Test Lock', cover: 'Test Garage' };
    expect(openingTarget(door({ lock: 'Test Lock' }), m)).toEqual({ t: 'lock', id: 5 });
    expect(openingTarget(door(both), m)).toEqual({ t: 'lock', id: 5 });
    expect(openingTarget(door({ ...both, type: 'door-garage' }), m)).toEqual({ t: 'cover', id: 7 });
    expect(openingTarget(door({ lock: 'Test Lock', type: 'door-garage' }), m)).toEqual({ t: 'lock', id: 5 });
    expect(openingTarget(op(both), m)).toEqual({ t: 'cover', id: 7 });
    expect(openingTarget(door(both), { covers: [], locks: [] })).toBeNull();
  });
  it('linkOpening sets, replaces and removes one link', () => {
    const doc = parseDoc({ ...base, openings: [door({ lock: 'Old', lockEntity: 'lock.old', sensor: 'S' }), op({ id: 'o2' })] });
    const a = linkOpening(doc, 0, 'lock', lock()); expect(a.openings![0]).toEqual(door({ sensor: 'S', lock: 'Test Lock', lockEntity: 'lock.test' }));
    expect(linkOpening(doc, 0, 'lock', { name: 'New' }).openings![0]).toEqual(door({ sensor: 'S', lock: 'New' }));   // no stale entity id
    expect(linkOpening(a, 0, 'lock', null).openings![0]).toEqual(door({ sensor: 'S' })); expect(a.openings![1]).toBe(doc.openings![1]);
    expect(doc.openings![0].lock).toBe('Old');
  });
});
