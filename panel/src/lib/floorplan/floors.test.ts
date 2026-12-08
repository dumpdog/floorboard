import { describe, expect, it } from 'vitest';
import { emptyModel } from '../model';
import { parseHash } from '../route';
import { parseDoc } from './edit';
import { classifySwipe, floorShort, groupRoomsByFloor, indicatorItems, litFloors, neighbour, orderFloors, parseRemembered, pickFloor, planKey, remember, swipeCandidate, swipeFollow, SWIPE, type SwipeSample } from './floors';
import { matchAll } from './match';
import type { Floor, FloorPlanDoc } from './types';
import fixture from '../../../tools/fixtures/three-floors/floorplan.json?raw';

const fl = (id: string, name: string, level?: number, short?: string): Floor => ({ id, name, svg: 'floorplans/' + id + '.svg', viewBox: '0 0 10 10', ...(level !== undefined ? { level } : {}), ...(short ? { short } : {}) });
const doc = (floors: Floor[], rooms: FloorPlanDoc['rooms'] = [], devices: FloorPlanDoc['devices'] = []): FloorPlanDoc => ({ version: 1, floors, rooms, devices });

describe('floor order and short labels', () => {
  it('orders by level, lowest first, whatever the array order', () => {
    expect(orderFloors([fl('u', 'Up', 1), fl('g', 'Ground', 0), fl('b', 'Basement', -1)]).map((f) => f.id)).toEqual(['b', 'g', 'u']);
  });
  it('keeps the array order when there are no levels, and for equal levels', () => {
    expect(orderFloors([fl('a', 'A'), fl('b', 'B'), fl('c', 'C')]).map((f) => f.id)).toEqual(['a', 'b', 'c']);
    expect(orderFloors([fl('x', 'X', 1), fl('y', 'Y', 1)]).map((f) => f.id)).toEqual(['x', 'y']);
  });
  it('a floor without level takes its array position (mixed plans stay predictable)', () => {
    expect(orderFloors([fl('a', 'A'), fl('b', 'B', 0), fl('c', 'C')]).map((f) => f.id)).toEqual(['a', 'b', 'c']);
  });
  it('does not change the input array', () => {
    const f = [fl('u', 'Up', 1), fl('g', 'G', 0)]; orderFloors(f); expect(f[0].id).toBe('u');
  });
  it('derives the short label: G, B, B2, the number, else the first letter', () => {
    expect(floorShort(fl('g', 'Ground floor', 0))).toBe('G');
    expect(floorShort(fl('b', 'Basement', -1))).toBe('B');
    expect(floorShort(fl('b2', 'Sub basement', -2))).toBe('B2');
    expect(floorShort(fl('u', 'Upstairs', 2))).toBe('2');
    expect(floorShort(fl('l', 'loft'))).toBe('L');
    expect(floorShort({ id: 'x', name: '', svg: 'x.svg', viewBox: '' })).toBe('X');
  });
  it('an explicit short wins and is cut to 3 characters', () => {
    expect(floorShort(fl('u', 'Upstairs', 1, '2F'))).toBe('2F');
    expect(floorShort(fl('u', 'Upstairs', 1, 'Attic'))).toBe('Att');
  });
  it('finds the neighbour up and down, null at the ends (no wrap)', () => {
    const o = orderFloors([fl('b', 'B', -1), fl('g', 'G', 0), fl('u', 'U', 1)]);
    expect(neighbour(o, 'g', 'up')?.id).toBe('u'); expect(neighbour(o, 'g', 'down')?.id).toBe('b');
    expect(neighbour(o, 'u', 'up')).toBeNull(); expect(neighbour(o, 'b', 'down')).toBeNull(); expect(neighbour(o, 'zz', 'up')).toBeNull();
  });
});

describe('parseDoc keeps level and short', () => {
  it('reads level (integers only) and short', () => {
    const d = parseDoc({ version: 1, floors: [{ id: 'a', svg: 'a.svg', level: -1, short: 'Bsmt!' }, { id: 'b', svg: 'b.svg', level: 1.5 }, { id: 'c', svg: 'c.svg', level: '2' }] });
    expect(d.floors[0].level).toBe(-1); expect(d.floors[0].short).toBe('Bsm');
    expect(d.floors[1].level).toBeUndefined(); expect(d.floors[2].level).toBeUndefined();
  });
  it('the three-floor fixture parses and is ordered upstairs, ground, basement', () => {
    const d = parseDoc(JSON.parse(fixture));
    expect(d.floors.map((f) => f.id)).toEqual(['upstairs', 'ground', 'basement']);
    expect(orderFloors(d.floors).map((f) => floorShort(f))).toEqual(['B', 'G', '1']);
  });
});

describe('swipe classifier', () => {
  const s = (o: Partial<SwipeSample> & { dx?: number; dy?: number }): SwipeSample => ({
    start: { x: 200, y: 400 }, end: { x: 200 + (o.dx ?? 0), y: 400 + (o.dy ?? 0) }, ms: 200, scale: 1, touches: 1, onDevice: false, ...o,
  });
  it('a long mostly vertical drag: finger up = up, finger down = down', () => {
    expect(classifySwipe(s({ dy: -120 }))).toBe('up');
    expect(classifySwipe(s({ dy: 120 }))).toBe('down');
    expect(classifySwipe(s({ dy: -90, dx: 30 }))).toBe('up');
  });
  it('too short is nothing, unless it is a fast flick', () => {
    expect(classifySwipe(s({ dy: -40 }))).toBeNull();
    expect(classifySwipe(s({ dy: -SWIPE.minDist }))).toBeNull();
    expect(classifySwipe(s({ dy: -40, ms: 60 }))).toBe('up');
    expect(classifySwipe(s({ dy: 30, ms: 40 }))).toBe('down');
    expect(classifySwipe(s({ dy: -10, ms: 5 }))).toBeNull();   // fast but tiny: a tap with jitter
  });
  it('needs |dy| > 1.5 |dx|', () => {
    expect(classifySwipe(s({ dy: -90, dx: 70 }))).toBeNull();
    expect(classifySwipe(s({ dy: -150, dx: 100 }))).toBeNull();   // exactly 1.5: not enough
    expect(classifySwipe(s({ dy: -151, dx: 100 }))).toBe('up');
    expect(classifySwipe(s({ dy: 0, dx: 200 }))).toBeNull();
  });
  it('only at the fitted zoom', () => {
    expect(classifySwipe(s({ dy: -120, scale: 1.05 }))).toBe('up');
    expect(classifySwipe(s({ dy: -120, scale: 1.2 }))).toBeNull();
    expect(classifySwipe(s({ dy: -120, scale: 4 }))).toBeNull();
  });
  it('one finger only, and not from a device button', () => {
    expect(classifySwipe(s({ dy: -120, touches: 2 }))).toBeNull();
    expect(classifySwipe(s({ dy: -120, onDevice: true }))).toBeNull();
  });
  it('the live candidate check ignores length but keeps the other rules', () => {
    expect(swipeCandidate(s({ dy: -12 }))).toBe(true);
    expect(swipeCandidate(s({ dy: -12, dx: 20 }))).toBe(false);
    expect(swipeCandidate(s({ dy: -12, scale: 2 }))).toBe(false);
  });
  it('the plan follows the finger at half speed, capped, with a soft stop at the end', () => {
    expect(swipeFollow(-40, true)).toBe(-20); expect(swipeFollow(500, true)).toBe(90);
    expect(Math.abs(swipeFollow(-1000, false))).toBeLessThan(37); expect(swipeFollow(-30, false)).toBeLessThan(0);
  });
});

describe('level indicator state', () => {
  const floors = [fl('u', 'Upstairs', 1), fl('g', 'Ground', 0), fl('b', 'Basement', -1)];
  it('lists the highest level first and marks the current floor and lit floors', () => {
    const it = indicatorItems(floors, 'g', new Set(['u']));
    expect(it.map((x) => x.id)).toEqual(['u', 'g', 'b']);
    expect(it.map((x) => x.short)).toEqual(['1', 'G', 'B']);
    expect(it.map((x) => x.current)).toEqual([false, true, false]);
    expect(it.map((x) => x.lit)).toEqual([true, false, false]);
  });
  it('lit floors come from placed lights and from rooms that have a light on', () => {
    const d = parseDoc(JSON.parse(fixture));
    const data = emptyModel(); data.loaded = true;
    data.rooms = [{ id: 1, name: 'Loft' }, { id: 2, name: 'Rec Room' }, { id: 3, name: 'Living Room' }];
    data.lights = [{ id: 10, name: 'Loft Lamp', roomId: 1, level: 1, on: true, online: true }, { id: 11, name: 'Rec Room Lights', roomId: 2, level: 0, on: false, online: true }, { id: 12, name: 'Living Room Lights', roomId: 3, level: 1, on: true, online: false }];
    const m = matchAll(d, data);
    expect([...litFloors(d, m.rooms, m.devices, data)]).toEqual(['upstairs']);   // Rec Room is off, the Living Room light is offline
    data.lights[1].on = true; data.lights[1].level = 1;
    expect([...litFloors(d, m.rooms, m.devices, data)].sort()).toEqual(['basement', 'upstairs']);
  });
});

describe('which floor opens, and remembering it', () => {
  const d = doc([fl('u', 'Up', 1), fl('g', 'Ground', 0), fl('b', 'Base', -1)]);
  it('deep link, then current, then remembered, then level 0, then the lowest', () => {
    expect(pickFloor(d, 'b', 'u', 'g')).toBe('b');
    expect(pickFloor(d, undefined, 'u', 'b')).toBe('b');
    expect(pickFloor(d, undefined, 'u')).toBe('u');
    expect(pickFloor(d, undefined, undefined)).toBe('g');
    expect(pickFloor(doc([fl('x', 'X', 3), fl('y', 'Y', 2)]), undefined, undefined)).toBe('y');
    expect(pickFloor(doc([fl('p', 'P'), fl('q', 'Q')]), undefined, undefined)).toBe('p');
  });
  it('ignores ids that are not floors of this plan', () => {
    expect(pickFloor(d, 'nope', 'gone', 'also-gone')).toBe('g');
  });
  it('remembers per plan, keeps the others, survives garbage', () => {
    const k = planKey(d);
    expect(k).toBe('b,g,u');
    let raw = remember(null, k, 'u'); expect(parseRemembered(raw)[k]).toBe('u');
    raw = remember(raw, 'other', 'x'); raw = remember(raw, k, 'b');
    expect(parseRemembered(raw)).toEqual({ other: 'x', [k]: 'b' });
    expect(parseRemembered('not json')).toEqual({}); expect(parseRemembered('[1]')).toEqual({}); expect(parseRemembered(null)).toEqual({});
    expect(parseRemembered('{"a":1,"b":"c"}')).toEqual({ b: 'c' });
  });
  it('keeps at most 8 plans', () => {
    let raw: string | null = null; for (let i = 0; i < 12; i++) raw = remember(raw, 'p' + i, 'f');
    expect(Object.keys(parseRemembered(raw))).toHaveLength(8); expect(parseRemembered(raw).p11).toBe('f'); expect(parseRemembered(raw).p0).toBeUndefined();
  });
});

describe('deep link #/home?floor=<id>', () => {
  it('parses the floor and keeps the page', () => {
    expect(parseHash('#/home?floor=upstairs')).toEqual({ page: 'home', floor: 'upstairs' });
    expect(parseHash('#/floorplan?floor=b%20x')).toEqual({ page: 'home', floor: 'b x' });
    expect(parseHash('#/home?floor=')).toEqual({ page: 'home' });
    expect(parseHash('#/home?other=1')).toEqual({ page: 'home' });
  });
  it('old links are unchanged', () => {
    expect(parseHash('#/home')).toEqual({ page: 'home' }); expect(parseHash('#/media')).toEqual({ page: 'media' });
    expect(parseHash('#/room/12')).toEqual({ page: 'room', roomId: 12 }); expect(parseHash('')).toEqual({ page: 'home' });
    expect(parseHash('#/media?floor=x')).toEqual({ page: 'media' });
  });
});

describe('rooms list grouped by floor', () => {
  const d = parseDoc(JSON.parse(fixture));
  const data = emptyModel(); data.loaded = true;
  data.rooms = ['Living Room', 'Loft', 'Rec Room', 'Study', 'Garden Shed'].map((name, i) => ({ id: i + 1, name }));
  const items = data.rooms.map((r) => ({ r }));
  it('groups under floors, highest level first, rooms off the plan under Other', () => {
    const g = groupRoomsByFloor(items, d, matchAll(d, data).rooms);
    expect(g.map((x) => x.name)).toEqual(['Upstairs', 'Ground floor', 'Basement', 'Other']);
    expect(g.map((x) => x.items.map((i) => i.r.name))).toEqual([['Loft', 'Study'], ['Living Room'], ['Rec Room'], ['Garden Shed']]);
  });
  it('drops empty groups', () => {
    const only = items.filter((i) => i.r.name === 'Loft');
    expect(groupRoomsByFloor(only, d, matchAll(d, data).rooms).map((x) => x.name)).toEqual(['Upstairs']);
  });
  it('one floor or no plan: a single group without a heading', () => {
    const one = doc([fl('g', 'Ground', 0)]);
    expect(groupRoomsByFloor(items, one, []).map((x) => [x.name, x.items.length])).toEqual([['', 5]]);
    expect(groupRoomsByFloor(items, null, []).map((x) => x.name)).toEqual(['']);
  });
  it('a room without floorId counts for the first floor', () => {
    const d2 = doc([fl('a', 'A', 0), fl('b', 'B', 1)], [{ svgId: 'r', roomName: 'Loft' }]);
    const g = groupRoomsByFloor(items.slice(1, 2), d2, matchAll(d2, data).rooms);
    expect(g.map((x) => x.name)).toEqual(['A']);
  });
});
