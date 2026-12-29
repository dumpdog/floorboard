import { DEVICE_KINDS, OPENING_TYPES, type DeviceKind, type DeviceMap, type Floor, type FloorPlanDoc, type Opening, type OpeningType, type RoomMap } from './types';

export const STORAGE_KEY = 'hp_floorplan';

const num = (v: unknown, d = 0) => (typeof v === 'number' && Number.isFinite(v) ? v : d);
const str = (v: unknown) => (typeof v === 'string' ? v : '');

/** Validate and normalise parsed JSON into a document. Throws with a readable message on a bad shape. */
export function parseDoc(raw: unknown): FloorPlanDoc {
  if (!raw || typeof raw !== 'object') throw new Error('floorplan.json must be an object');
  const o = raw as Record<string, unknown>;
  if (!Array.isArray(o.floors) || o.floors.length === 0) throw new Error('floors[] is missing or empty');
  const floors = o.floors.map((f, i) => {
    const x = (f ?? {}) as Record<string, unknown>;
    if (!str(x.id) || !str(x.svg)) throw new Error('floors[' + i + '] needs id and svg');
    const fl: Floor = { id: str(x.id), name: str(x.name) || str(x.id), svg: str(x.svg), viewBox: str(x.viewBox) || '0 0 1000 640' };
    if (str(x.image)) fl.image = str(x.image);
    if (typeof x.level === 'number' && Number.isInteger(x.level)) fl.level = x.level;
    if (str(x.short)) fl.short = str(x.short).slice(0, 3);
    return fl;
  });
  const rooms: RoomMap[] = (Array.isArray(o.rooms) ? o.rooms : []).map((r, i) => {
    const x = (r ?? {}) as Record<string, unknown>;
    if (!str(x.roomName) && !str(x.label)) throw new Error('rooms[' + i + '] needs roomName or label');
    if (!str(x.svgId) && !str(x.polygon)) throw new Error('rooms[' + i + '] needs svgId or polygon');
    const out: RoomMap = {};
    if (str(x.roomName)) out.roomName = str(x.roomName);
    if (str(x.label)) out.label = str(x.label);
    if (str(x.floorId)) out.floorId = str(x.floorId);
    if (str(x.svgId)) out.svgId = str(x.svgId);
    if (str(x.polygon)) out.polygon = str(x.polygon);
    if (typeof x.roomId === 'number') out.roomId = x.roomId;
    return out;
  });
  const devices: DeviceMap[] = (Array.isArray(o.devices) ? o.devices : []).map((d, i) => {
    const x = (d ?? {}) as Record<string, unknown>;
    if (!DEVICE_KINDS.includes(x.kind as DeviceKind)) throw new Error('devices[' + i + '].kind must be one of ' + DEVICE_KINDS.join(', '));
    if (!str(x.name)) throw new Error('devices[' + i + '] needs name');
    const out: DeviceMap = { kind: x.kind as DeviceKind, name: str(x.name), x: num(x.x), y: num(x.y), floorId: str(x.floorId) || floors[0].id };
    if (str(x.room)) out.room = str(x.room);
    if (str(x.light)) out.light = str(x.light);
    if (typeof x.id === 'number') out.id = x.id;
    if (x.icon === 'bulb' || x.icon === 'strip') out.icon = x.icon;
    if (Number.isFinite(x.x2) && Number.isFinite(x.y2)) { out.x2 = x.x2 as number; out.y2 = x.y2 as number; }
    if (Array.isArray(x.points) && x.points.length >= 2 && x.points.every((p) => Array.isArray(p) && p.length === 2 && p.every(Number.isFinite))) out.points = x.points.map((p) => [p[0], p[1]]);
    return out;
  });
  const openings: Opening[] = (Array.isArray(o.openings) ? o.openings : []).map((p, i) => {
    const x = (p ?? {}) as Record<string, unknown>;
    if (!str(x.id)) throw new Error('openings[' + i + '] needs id');
    if (!OPENING_TYPES.includes(x.type as OpeningType)) throw new Error('openings[' + i + '].type must be one of ' + OPENING_TYPES.join(', '));
    const len = num(x.length);
    if (len <= 0) throw new Error('openings[' + i + '].length must be greater than 0');
    const out: Opening = { id: str(x.id), type: x.type as OpeningType, floorId: str(x.floorId) || floors[0].id, x: num(x.x), y: num(x.y), angle: num(x.angle), length: len };
    if (str(x.sensor)) out.sensor = str(x.sensor);
    if (str(x.sensorEntity)) out.sensorEntity = str(x.sensorEntity);
    if (str(x.cover)) out.cover = str(x.cover);
    if (str(x.coverEntity)) out.coverEntity = str(x.coverEntity);
    if (str(x.lock)) out.lock = str(x.lock);
    if (str(x.lockEntity)) out.lockEntity = str(x.lockEntity);
    if (str(x.label)) out.label = str(x.label);
    if (x.flip === true) out.flip = true;
    return out;
  });
  const doc: FloorPlanDoc = { version: 1, floors, rooms, devices };
  if (openings.length > 0) doc.openings = openings;   // omitted when empty so older plans round-trip unchanged
  return doc;
}

export function serializeDoc(doc: FloorPlanDoc): string { return JSON.stringify(doc, null, 2) + '\n'; }

export function addDevice(doc: FloorPlanDoc, d: DeviceMap): FloorPlanDoc { return { ...doc, devices: [...doc.devices, d] }; }
/** Move a device's anchor to (x, y). A strip light's other points move by the same amount. */
export function moveDevice(doc: FloorPlanDoc, index: number, x: number, y: number): FloorPlanDoc {
  return mapDevice(doc, index, (d) => {
    const nx = Math.round(x), ny = Math.round(y), dx = nx - d.x, dy = ny - d.y;
    const out: DeviceMap = { ...d, x: nx, y: ny };
    if (d.points) out.points = d.points.map(([px, py]) => [px + dx, py + dy]);
    if (d.x2 !== undefined) out.x2 = d.x2 + dx;
    if (d.y2 !== undefined) out.y2 = d.y2 + dy;
    return out;
  });
}
const mapDevice = (doc: FloorPlanDoc, index: number, f: (d: DeviceMap) => DeviceMap): FloorPlanDoc => ({ ...doc, devices: doc.devices.map((d, i) => (i === index ? f(d) : d)) });

// ---- strip lights: a light drawn as a line ----
export function isStripDevice(d: DeviceMap): boolean {
  return d.kind === 'light' && (d.icon === 'strip' || (d.points?.length ?? 0) >= 2 || (d.x2 !== undefined && d.y2 !== undefined));
}
export function stripPoints(d: DeviceMap): [number, number][] {
  return d.points && d.points.length >= 2 ? d.points : [[d.x, d.y], [d.x2 ?? d.x + 90, d.y2 ?? d.y]];
}
/** The device as a strip with these vertices; the anchor follows the first one. */
function withPoints(d: DeviceMap, points: [number, number][]): DeviceMap {
  const { x2: _x2, y2: _y2, ...rest } = d;
  return { ...rest, icon: 'strip', points, x: points[0][0], y: points[0][1] };
}
export function setDeviceIcon(doc: FloorPlanDoc, index: number, icon: 'bulb' | 'strip'): FloorPlanDoc {
  return mapDevice(doc, index, (d) => {
    if (d.kind !== 'light') return d;
    if (icon === 'bulb') {
      const { icon: _icon, x2: _x2, y2: _y2, points: _points, ...rest } = d;
      return rest;
    }
    if (isStripDevice(d)) return { ...d, icon: 'strip' };
    return { ...d, icon: 'strip', points: [[d.x - 45, d.y], [d.x + 45, d.y]] };
  });
}
export function moveDevicePoint(doc: FloorPlanDoc, index: number, ptIndex: number, x: number, y: number): FloorPlanDoc {
  return mapDevice(doc, index, (d) => {
    if (!isStripDevice(d) || !stripPoints(d)[ptIndex]) return d;
    return withPoints(d, stripPoints(d).map((p, i) => (i === ptIndex ? [Math.round(x), Math.round(y)] : p)));
  });
}
/** A new bend halfway between the last two points. */
export function addStripPoint(doc: FloorPlanDoc, index: number): FloorPlanDoc {
  return mapDevice(doc, index, (d) => {
    if (!isStripDevice(d)) return d;
    const pts = stripPoints(d), a = pts[pts.length - 2], b = pts[pts.length - 1];
    return withPoints(d, [...pts.slice(0, -1), [Math.round((a[0] + b[0]) / 2), Math.round((a[1] + b[1]) / 2)], b]);
  });
}
/** Remove a point (default: the last bend); a strip keeps at least two. */
export function removeStripPoint(doc: FloorPlanDoc, index: number, ptIndex?: number): FloorPlanDoc {
  return mapDevice(doc, index, (d) => {
    if (!isStripDevice(d)) return d;
    const pts = stripPoints(d), at = ptIndex ?? pts.length - 2;
    if (pts.length <= 2 || !pts[at]) return d;
    return withPoints(d, pts.filter((_, i) => i !== at));
  });
}
export function deleteDevice(doc: FloorPlanDoc, index: number): FloorPlanDoc { return { ...doc, devices: doc.devices.filter((_, i) => i !== index) }; }

/** Link an opening to a lock or a cover (null removes the link). The entity id is only written when the host reports one. */
export function linkOpening(doc: FloorPlanDoc, index: number, kind: 'lock' | 'cover', item: { name: string; entityId?: string } | null): FloorPlanDoc {
  return { ...doc, openings: doc.openings?.map((o, i) => {
    if (i !== index) return o;
    const out = { ...o }; delete out[kind]; delete out[`${kind}Entity`];
    if (item) { out[kind] = item.name; if (item.entityId) out[`${kind}Entity`] = item.entityId; }
    return out;
  }) };
}

/** Point a shape (svgId on a floor) at a home system room name; replaces an existing assignment for that shape. */
export function assignRoom(doc: FloorPlanDoc, floorId: string, svgId: string, roomName: string): FloorPlanDoc {
  const rest = doc.rooms.filter((r) => !(r.svgId === svgId && (r.floorId ?? floorId) === floorId));
  return { ...doc, rooms: [...rest, { floorId, svgId, roomName }] };
}
export function unassignRoom(doc: FloorPlanDoc, floorId: string, svgId: string): FloorPlanDoc {
  return { ...doc, rooms: doc.rooms.filter((r) => !(r.svgId === svgId && (r.floorId ?? floorId) === floorId)) };
}

export function loadLocal(storage: Pick<Storage, 'getItem'> | undefined): FloorPlanDoc | null {
  try {
    const t = storage?.getItem(STORAGE_KEY);
    return t ? parseDoc(JSON.parse(t)) : null;
  } catch { return null; }
}
export function saveLocal(storage: Pick<Storage, 'setItem'> | undefined, doc: FloorPlanDoc): void {
  try { storage?.setItem(STORAGE_KEY, serializeDoc(doc)); } catch { /* storage may be blocked */ }
}
