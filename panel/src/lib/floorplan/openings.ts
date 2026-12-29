// Doors and windows on the floor plan (floorplan.json openings[], docs/FLOORPLAN.md): geometry, drawing primitives, sensor state, matching and
// the room an opening sits in. Pure functions, no DOM (except roomPolygons, which parses the SVG text), shared by the panel and the admin editor.
import type { Alarm, Cover, SecuritySensor } from '../protocol';
import { alarmLook } from '../security';
import { norm } from './match';
import type { ShapeGeom } from './style';
import type { MatchedRoom, Opening, OpeningType } from './types';

export interface Pt { x: number; y: number }

// ---- sizes ----

/** Defaults in SVG units for a plan whose viewBox is 1000 wide (a 36 inch door is about 60 units in the sample plan). Scale with `unitOf(viewBox width)`. */
export const DEFAULT_LENGTH: Record<OpeningType, number> = { 'door-exterior': 60, 'door-interior': 56, 'door-bifold': 60, 'door-garage': 150, window: 80 };
export const MIN_LENGTH: Record<OpeningType, number> = { 'door-exterior': 36, 'door-interior': 36, 'door-bifold': 30, 'door-garage': 100, window: 24 };
export const MAX_LENGTH: Record<OpeningType, number> = { 'door-exterior': 120, 'door-interior': 120, 'door-bifold': 160, 'door-garage': 320, window: 400 };
export const TYPE_LABEL: Record<OpeningType, string> = { 'door-exterior': 'Exterior door', 'door-interior': 'Interior door', 'door-bifold': 'Bifold door', 'door-garage': 'Garage door', window: 'Window' };
export const isDoor = (t: OpeningType): boolean => t !== 'window';

/** Scale factor of a plan: its viewBox width over 1000, so defaults and limits follow the drawing's unit. */
export function unitOf(viewBoxWidth: number): number { return viewBoxWidth > 0 && Number.isFinite(viewBoxWidth) ? viewBoxWidth / 1000 : 1; }
export const defaultLength = (t: OpeningType, unit = 1): number => Math.round(DEFAULT_LENGTH[t] * unit);
export const clampLength = (t: OpeningType, len: number, unit = 1): number => {
  const v = Number.isFinite(len) ? len : DEFAULT_LENGTH[t] * unit;
  return Math.round(Math.min(MAX_LENGTH[t] * unit, Math.max(MIN_LENGTH[t] * unit, v)) * 10) / 10;
};

// ---- geometry ----

const RAD = Math.PI / 180;
/** Angle in [0, 360). */
export const normAngle = (a: number): number => { const r = ((a % 360) + 360) % 360; return Math.round(r * 100) / 100 === 360 ? 0 : Math.round(r * 100) / 100; };
export const axis = (angleDeg: number): Pt => ({ x: Math.cos(angleDeg * RAD), y: Math.sin(angleDeg * RAD) });

/** The two ends of the opening along the wall (a = start, b = end; for a door the hinge is at a). */
export function endpoints(o: Pick<Opening, 'x' | 'y' | 'angle' | 'length'>): [Pt, Pt] {
  const u = axis(o.angle), h = o.length / 2;
  return [{ x: o.x - u.x * h, y: o.y - u.y * h }, { x: o.x + u.x * h, y: o.y + u.y * h }];
}

/** Turn by `deg` (positive = clockwise on the screen, as SVG angles do). */
export const rotated = <T extends Opening>(o: T, deg: number): T => ({ ...o, angle: normAngle(o.angle + deg) });

/** Round to the nearest multiple of `step` degrees (default 90: along the walls of a square plan). */
export const snapAngle = (angle: number, step = 90): number => normAngle(Math.round(angle / step) * step);
/** Snap only when within `tol` degrees of a multiple of `step`, else keep the angle (a soft snap for free rotation). */
export function snapAngleSoft(angle: number, step = 90, tol = 8): number {
  const s = snapAngle(angle, step), d = Math.abs(((angle - s + 540) % 360) - 180);
  return d <= tol ? s : normAngle(angle);
}

/** Angle (degrees) of the vector from `from` to `to`, folded to [0, 180) because a wall has no direction. */
export function wallAngle(from: Pt, to: Pt): number { const d = (((Math.atan2(to.y - from.y, to.x - from.x) / RAD) % 180) + 180) % 180; return Math.round(d * 100) / 100; }

/** Dragging the end handle `which` to `p`: the other end stays put, the new length is the distance along the opening's axis (clamped to the limits). */
export function resizeFromEnd(o: Opening, which: 'a' | 'b', p: Pt, unit = 1): Pick<Opening, 'x' | 'y' | 'length'> {
  const [a, b] = endpoints(o), fixed = which === 'a' ? b : a, u = axis(o.angle);
  const dir = which === 'a' ? -1 : 1;   // from the fixed end towards the dragged one
  const raw = ((p.x - fixed.x) * u.x + (p.y - fixed.y) * u.y) * dir;
  const length = clampLength(o.type, raw, unit);
  const cx = fixed.x + u.x * dir * length / 2, cy = fixed.y + u.y * dir * length / 2;
  return { x: round1(cx), y: round1(cy), length };
}
const round1 = (n: number) => Math.round(n * 10) / 10;

/** The point the rotate handle sits at: `dist` units out from the centre, perpendicular to the wall on the swing side. */
export function rotateHandle(o: Opening, dist: number): Pt {
  const u = axis(o.angle + 90), s = o.flip ? -1 : 1;
  return { x: o.x + u.x * dist * s, y: o.y + u.y * dist * s };
}
/** The angle an opening gets when its rotate handle is dragged to `p` (inverse of rotateHandle). */
export function angleFromHandle(o: Pick<Opening, 'x' | 'y' | 'flip'>, p: Pt): number {
  const a = Math.atan2(p.y - o.y, p.x - o.x) / RAD;
  return normAngle(a - 90 + (o.flip ? 180 : 0));
}

/** Move so the opening's centre is at (x, y), kept inside the box when one is given. */
export function moveTo<T extends Opening>(o: T, x: number, y: number, box?: { x: number; y: number; w: number; h: number }): T {
  let nx = x, ny = y;
  if (box) { nx = Math.min(box.x + box.w, Math.max(box.x, nx)); ny = Math.min(box.y + box.h, Math.max(box.y, ny)); }
  return { ...o, x: round1(nx), y: round1(ny) };
}

/** Snap the opening onto the nearest wall segment (a [a, b] pair of points) within `tol` units: the angle follows the wall, the centre lands on it. Null when no wall is near. */
export function snapToWall(o: Opening, walls: [Pt, Pt][], tol: number): Pick<Opening, 'x' | 'y' | 'angle'> | null {
  let best: { d: number; q: Pt; angle: number } | null = null;
  for (const [a, b] of walls) {
    const vx = b.x - a.x, vy = b.y - a.y, l2 = vx * vx + vy * vy;
    if (l2 === 0) continue;
    const t = Math.min(1, Math.max(0, ((o.x - a.x) * vx + (o.y - a.y) * vy) / l2));
    const q = { x: a.x + vx * t, y: a.y + vy * t }, d = Math.hypot(o.x - q.x, o.y - q.y);
    if (d <= tol && (!best || d < best.d)) best = { d, q, angle: wallAngle(a, b) };
  }
  return best ? { x: round1(best.q.x), y: round1(best.q.y), angle: best.angle } : null;
}

/** New opening of `type` at (x, y) with the default length for the plan's unit. Ids are `o1`, `o2`, ... and never reuse a taken one. */
export function newOpening(type: OpeningType, floorId: string, x: number, y: number, taken: Iterable<string>, unit = 1): Opening {
  const used = new Set(taken); let n = 1; while (used.has('o' + n)) n++;
  return { id: 'o' + n, type, floorId, x: round1(x), y: round1(y), angle: 0, length: defaultLength(type, unit) };
}

/** Axis-aligned box around an opening (including a door's swing), for fitting the plan to everything drawn. */
export function openingBounds(o: Pick<Opening, 'x' | 'y' | 'angle' | 'length' | 'type'>): { x0: number; y0: number; x1: number; y1: number } {
  const r = o.type === 'door-exterior' || o.type === 'door-interior' ? o.length : o.length / 2;
  return { x0: o.x - r, y0: o.y - r, x1: o.x + r, y1: o.y + r };
}

// ---- drawing primitives (local frame: the wall runs along x, the opening is centred on the origin, the swing side is +y) ----

export type ShapeClass = 'gap' | 'leaf' | 'arc' | 'frame' | 'pane' | 'seg' | 'panel';
export type Shape =
  | { t: 'line'; c: ShapeClass; x1: number; y1: number; x2: number; y2: number }
  | { t: 'rect'; c: ShapeClass; x: number; y: number; w: number; h: number }
  | { t: 'path'; c: ShapeClass; d: string };

const f = (n: number) => String(Math.round(n * 100) / 100);

/** What to draw for an opening, in its local frame. `unit` scales the wall thickness with the plan. */
export function openingShapes(o: Pick<Opening, 'type' | 'length' | 'flip'>, unit = 1): Shape[] {
  const L = o.length, h = L / 2, sy = o.flip ? -1 : 1, T = 12 * unit;
  switch (o.type) {
    case 'door-exterior':
      return [
        { t: 'rect', c: 'gap', x: -h, y: -T / 2, w: L, h: T },
        { t: 'line', c: 'leaf', x1: -h, y1: 0, x2: -h, y2: sy * L },
        { t: 'path', c: 'arc', d: `M ${f(-h)} ${f(sy * L)} A ${f(L)} ${f(L)} 0 0 ${sy > 0 ? 0 : 1} ${f(h)} 0` },
      ];
    case 'door-interior':
      return [
        { t: 'rect', c: 'gap', x: -h, y: -T * 0.3, w: L, h: T * 0.6 },
        { t: 'line', c: 'leaf', x1: -h, y1: 0, x2: -h, y2: sy * L },
        { t: 'path', c: 'arc', d: `M ${f(-h)} ${f(sy * L)} A ${f(L)} ${f(L)} 0 0 ${sy > 0 ? 0 : 1} ${f(h)} 0` },
      ];
    case 'door-bifold': {
      const d = L * 0.35;
      return [
        { t: 'rect', c: 'gap', x: -h, y: -T * 0.3, w: L, h: T * 0.6 },
        { t: 'path', c: 'leaf', d: `M ${f(-h)} 0 L 0 ${f(sy * d)} L ${f(h)} 0` },
      ];
    }
    case 'door-garage': {
      const n = Math.max(3, Math.round(L / (36 * unit))), out: Shape[] = [{ t: 'rect', c: 'panel', x: -h, y: -T * 0.6, w: L, h: T * 1.2 }];
      for (let i = 1; i < n; i++) out.push({ t: 'line', c: 'seg', x1: -h + (L * i) / n, y1: -T * 0.6, x2: -h + (L * i) / n, y2: T * 0.6 });
      return out;
    }
    default:   // window: two long edges, a centre pane line and end caps
      return [
        { t: 'rect', c: 'frame', x: -h, y: -T * 0.4, w: L, h: T * 0.8 },
        { t: 'line', c: 'pane', x1: -h, y1: 0, x2: h, y2: 0 },
        ...(L >= 120 * unit ? [{ t: 'line', c: 'pane', x1: -h + L / 3, y1: -T * 0.4, x2: -h + L / 3, y2: T * 0.4 } as Shape, { t: 'line', c: 'pane', x1: h - L / 3, y1: -T * 0.4, x2: h - L / 3, y2: T * 0.4 } as Shape] : []),
      ];
  }
}

/** A generous tap target in the local frame (covers the swing of a door). */
export function hitRect(o: Pick<Opening, 'type' | 'length' | 'flip'>, unit = 1): { x: number; y: number; w: number; h: number } {
  const L = o.length, sy = o.flip ? -1 : 1, T = Math.max(26 * unit, 12 * unit);
  if (!isDoor(o.type) || o.type === 'door-garage') return { x: -L / 2, y: -T / 2, w: L, h: T };
  if (o.type === 'door-bifold') {
    const d = Math.max(L * 0.35, T / 2);
    return { x: -L / 2, y: sy > 0 ? -T / 2 : -d, w: L, h: d + T / 2 };
  }
  return { x: -L / 2, y: sy > 0 ? -T / 2 : -L, w: L, h: L + T / 2 };
}

export const openingTransform = (o: Pick<Opening, 'x' | 'y' | 'angle'>): string => `translate(${f(o.x)} ${f(o.y)}) rotate(${f(o.angle)})`;

// ---- sensors: matching and state ----

export const OPENING_CLASSES = ['door', 'window', 'garage_door', 'opening'] as const;
export const isOpeningSensor = (s: Pick<SecuritySensor, 'class'>): boolean => (OPENING_CLASSES as readonly string[]).includes(s.class);
export const isMotionSensor = (s: Pick<SecuritySensor, 'class'>): boolean => s.class === 'motion' || s.class === 'occupancy' || s.class === 'presence';

/** The sensor an opening is linked to: the entity id when the bus reports one (and the opening names one), else the name, case-insensitively. */
export function matchSensor(o: Pick<Opening, 'sensor' | 'sensorEntity'>, sensors: SecuritySensor[]): SecuritySensor | undefined {
  const ent = (o.sensorEntity ?? '').trim().toLowerCase();
  if (ent) { const s = sensors.find((x) => (x.entityId ?? '').toLowerCase() === ent); if (s) return s; }
  const n = norm(o.sensor);
  return n ? sensors.find((x) => norm(x.name) === n) : undefined;
}
export const isLinked = (o: Pick<Opening, 'sensor' | 'sensorEntity'>): boolean => !!(o.sensor?.trim() || o.sensorEntity?.trim());

/** Does an opening point at this sensor (by entity id or name)? Used to find sensors that are not placed yet. */
export function opensSensor(o: Pick<Opening, 'sensor' | 'sensorEntity'>, s: SecuritySensor): boolean {
  const ent = (o.sensorEntity ?? '').trim().toLowerCase();
  if (ent && (s.entityId ?? '').toLowerCase() === ent) return true;
  const n = norm(o.sensor);
  return !!n && norm(s.name) === n;
}

/** Door and window sensors that no opening points at yet. */
export function unplacedSensors(openings: Opening[], sensors: SecuritySensor[]): SecuritySensor[] {
  return sensors.filter((s) => isOpeningSensor(s) && !openings.some((o) => opensSensor(o, s)));
}

/** Is any alarm armed (or alarming)? An open door matters most then. */
export function anyArmed(alarms: Pick<Alarm, 'state' | 'online'>[]): boolean {
  return alarms.some((a) => a.online && (alarmLook(a.state).armed || a.state === 'triggered' || a.state === 'pending'));
}

export type OpeningState = 'unlinked' | 'closed' | 'open' | 'armed-open' | 'offline';

/** unlinked = no sensor named; offline = the sensor is unavailable or not on the bus; open while armed is the loud one. */
export function openingState(o: Pick<Opening, 'sensor' | 'sensorEntity'>, sensor: SecuritySensor | undefined, armed: boolean): OpeningState {
  if (!isLinked(o)) return 'unlinked';
  if (!sensor || !sensor.online) return 'offline';
  return sensor.on ? (armed ? 'armed-open' : 'open') : 'closed';
}

/** Is the cover the door itself (a garage door or gate), not a shade hanging in front of a window? */
export const isDoorCover = (o: Pick<Opening, 'type'>, c: Pick<Cover, 'guarded'>): boolean => c.guarded || o.type === 'door-garage';

/** The state with the linked cover taken in: a garage door or gate that is not closed is open, whatever the sensor says (and the other way round).
 *  A shade says nothing about its window, so it leaves the state alone. */
export function openingStateWithCover(o: Pick<Opening, 'type'>, base: OpeningState, c: Pick<Cover, 'guarded' | 'online' | 'state'> | undefined, armed: boolean): OpeningState {
  if (!c || !isDoorCover(o, c) || !c.online || c.state === 'unknown') return base;
  return c.state !== 'closed' || base === 'open' || base === 'armed-open' ? (armed ? 'armed-open' : 'open') : 'closed';
}

export type OpeningMode = 'security' | 'home';
/** Classes of the drawn opening: the state, the view it is in and whether taps are on. On the Home plan only an open door or window gets a colour. */
export function openingClasses(state: OpeningState, mode: OpeningMode, interactive: boolean): string {
  const shown = mode === 'home' && state !== 'open' && state !== 'armed-open' ? 'plain' : state;
  return ['opn', 'st-' + shown, 'mode-' + mode, interactive ? 'tap' : ''].filter(Boolean).join(' ');
}

export function stateWord(state: OpeningState, o: Pick<Opening, 'type'>): string {
  switch (state) {
    case 'unlinked': return 'No sensor linked';
    case 'offline': return 'Sensor offline';
    case 'closed': return 'Closed';
    default: return 'Open';
  }
}

/** "5 min ago", "2 h ago", "3 d ago"; '' when unknown (0). */
export function agoText(changedMs: number, nowMs: number): string {
  if (!changedMs || changedMs > nowMs + 60000) return '';
  const s = Math.max(0, Math.round((nowMs - changedMs) / 1000));
  if (s < 60) return 'just now';
  if (s < 3600) return Math.round(s / 60) + ' min ago';
  if (s < 86400) return Math.round(s / 3600) + ' h ago';
  return Math.round(s / 86400) + ' d ago';
}

// ---- which room an opening sits in ----

/** Points of a plan shape (rect, polygon, or a path made of M L H V Z; curves count by their end points). Null when it has none. */
export function shapePolygon(g: ShapeGeom): Pt[] | null {
  const num = (s: string | undefined) => (s === undefined ? NaN : parseFloat(s));
  if (g.tag === 'rect') {
    const x = num(g.attrs.x) || 0, y = num(g.attrs.y) || 0, w = num(g.attrs.width), h = num(g.attrs.height);
    return w > 0 && h > 0 ? [{ x, y }, { x: x + w, y }, { x: x + w, y: y + h }, { x, y: y + h }] : null;
  }
  if (g.tag === 'polygon') return parsePoints(g.attrs.points ?? '');
  return parsePathPoints(g.attrs.d ?? '');
}

export function parsePoints(s: string): Pt[] | null {
  const n = s.trim().split(/[\s,]+/).filter(Boolean).map(Number);
  if (n.length < 6 || n.length % 2 !== 0 || n.some((v) => !Number.isFinite(v))) return null;
  const out: Pt[] = []; for (let i = 0; i < n.length; i += 2) out.push({ x: n[i], y: n[i + 1] });
  return out;
}

function parsePathPoints(d: string): Pt[] | null {
  const tokens = d.match(/[a-zA-Z]|-?\d*\.?\d+(?:e[-+]?\d+)?/g) ?? [];
  const pts: Pt[] = []; let i = 0, cmd = '', cx = 0, cy = 0, sx = 0, sy = 0;
  const take = (n: number): number[] | null => { const v: number[] = []; for (let k = 0; k < n; k++) { const t = tokens[i + k]; if (t === undefined || /^[a-zA-Z]$/.test(t)) return null; v.push(Number(t)); } i += n; return v; };
  while (i < tokens.length) {
    if (/^[a-zA-Z]$/.test(tokens[i])) { cmd = tokens[i++]; if (cmd === 'z' || cmd === 'Z') { cx = sx; cy = sy; continue; } }
    const rel = cmd === cmd.toLowerCase(), C = cmd.toUpperCase();
    const arity = { M: 2, L: 2, T: 2, H: 1, V: 1, C: 6, S: 4, Q: 4, A: 7 }[C];
    if (!arity) return null;
    const v = take(arity); if (!v) return null;
    if (C === 'H') cx = rel ? cx + v[0] : v[0];
    else if (C === 'V') cy = rel ? cy + v[0] : v[0];
    else { const ex = v[arity - 2], ey = v[arity - 1]; cx = rel ? cx + ex : ex; cy = rel ? cy + ey : ey; }
    if (C === 'M') { sx = cx; sy = cy; cmd = rel ? 'l' : 'L'; }
    pts.push({ x: cx, y: cy });
  }
  return pts.length >= 3 ? pts : null;
}

/** Ray casting: is the point inside the polygon? */
export function pointInPolygon(p: Pt, poly: Pt[]): boolean {
  let inside = false;
  for (let i = 0, j = poly.length - 1; i < poly.length; j = i++) {
    const a = poly[i], b = poly[j];
    if ((a.y > p.y) !== (b.y > p.y) && p.x < ((b.x - a.x) * (p.y - a.y)) / (b.y - a.y) + a.x) inside = !inside;
  }
  return inside;
}
export function distToPolygon(p: Pt, poly: Pt[]): number {
  let best = Infinity;
  for (let i = 0, j = poly.length - 1; i < poly.length; j = i++) {
    const a = poly[j], b = poly[i], vx = b.x - a.x, vy = b.y - a.y, l2 = vx * vx + vy * vy;
    const t = l2 === 0 ? 0 : Math.min(1, Math.max(0, ((p.x - a.x) * vx + (p.y - a.y) * vy) / l2));
    best = Math.min(best, Math.hypot(p.x - (a.x + vx * t), p.y - (a.y + vy * t)));
  }
  return best;
}
export function polygonArea(poly: Pt[]): number {
  let s = 0; for (let i = 0, j = poly.length - 1; i < poly.length; j = i++) s += (poly[j].x + poly[i].x) * (poly[j].y - poly[i].y);
  return Math.abs(s / 2);
}

export interface RoomPoly { index: number; roomId: number | null; name: string; poly: Pt[] }

/** The room containing the point (the smallest one when shapes nest); an opening sits on a wall, so a point just outside every room falls back to the nearest one within `maxDist`. */
export function roomAtPoint(p: Pt, rooms: RoomPoly[], maxDist = 60): RoomPoly | null {
  const inside = rooms.filter((r) => pointInPolygon(p, r.poly)).sort((a, b) => polygonArea(a.poly) - polygonArea(b.poly));
  if (inside.length > 0) return inside[0];
  let best: RoomPoly | null = null, bd = maxDist;
  for (const r of rooms) { const d = distToPolygon(p, r.poly); if (d <= bd) { bd = d; best = r; } }
  return best;
}

const roomLabel = (m: MatchedRoom): string => (m.map.roomName || m.map.label || '').trim();

/** Polygons of the rooms drawn on a floor: from the SVG shapes (rect, polygon, path by svgId) and from `polygon` rooms. Browser only for svgId rooms (needs DOMParser). */
export function roomPolygons(svgText: string, rooms: MatchedRoom[], floorId: string, firstFloorId: string): RoomPoly[] {
  const out: RoomPoly[] = [];
  let doc: Document | null = null;
  if (typeof DOMParser !== 'undefined' && rooms.some((r) => r.map.svgId)) { try { doc = new DOMParser().parseFromString(svgText, 'image/svg+xml'); } catch { doc = null; } }
  for (const r of rooms) {
    if ((r.map.floorId ?? firstFloorId) !== floorId) continue;
    let poly: Pt[] | null = null;
    if (r.map.polygon) poly = parsePoints(r.map.polygon);
    else if (r.map.svgId && doc) {
      const el = [...doc.getElementsByTagName('*')].find((e) => e.getAttribute('id') === r.map.svgId);
      if (el) {
        const tag = el.tagName.toLowerCase();
        const pick = (names: string[]) => { const a: Record<string, string> = {}; for (const n of names) { const v = el.getAttribute(n); if (v !== null) a[n] = v; } return a; };
        if (tag === 'rect') poly = shapePolygon({ tag: 'rect', attrs: pick(['x', 'y', 'width', 'height']) });
        else if (tag === 'polygon') poly = shapePolygon({ tag: 'polygon', attrs: pick(['points']) });
        else if (tag === 'path') poly = shapePolygon({ tag: 'path', attrs: pick(['d']) });
      }
    }
    if (poly) out.push({ index: r.index, roomId: r.roomId, name: roomLabel(r), poly });
  }
  return out;
}

/** The plan room an opening sits in, by name ('' when there is none near). */
export function openingRoomName(o: Pick<Opening, 'x' | 'y'>, rooms: RoomPoly[]): string { return roomAtPoint(o, rooms)?.name ?? ''; }

/** For sensors that have no Home Assistant area: the plan room of the opening they are placed on. Keyed by sensor id; only sensors that are placed. */
export function placedRooms(openings: Opening[], sensors: SecuritySensor[], polysByFloor: Record<string, RoomPoly[]>, firstFloorId: string): Map<number, string> {
  const out = new Map<number, string>();
  for (const o of openings) {
    const s = matchSensor(o, sensors); if (!s || out.has(s.id)) continue;
    const name = openingRoomName(o, polysByFloor[o.floorId || firstFloorId] ?? []);
    if (name) out.set(s.id, name);
  }
  return out;
}

/** Ids of the Home Assistant rooms where a motion or occupancy sensor is detecting something right now. */
export function motionRoomIds(sensors: SecuritySensor[], isUnassigned: (roomId: number) => boolean): Set<number> {
  const out = new Set<number>();
  for (const s of sensors) if (isMotionSensor(s) && s.online && s.on && !isUnassigned(s.roomId)) out.add(s.roomId);
  return out;
}
