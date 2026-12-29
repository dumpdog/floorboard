// floorplan.json (docs/FLOORPLAN.md). Everything is matched by NAME so a home system rebuild that changes ids still maps.

export type DeviceKind = 'light' | 'fan' | 'shade' | 'media' | 'thermostat' | 'lock' | 'scene';
export const DEVICE_KINDS: DeviceKind[] = ['light', 'fan', 'shade', 'media', 'thermostat', 'lock', 'scene'];

export interface Floor {
  id: string; name: string; svg: string; viewBox: string;
  /** Optional background picture (a render of the floor, same aspect ratio as viewBox): a file under floorplans/ in the panel project, or an absolute URL. Rooms and devices are still drawn from the SVG over it. */
  image?: string;
  /** Optional storey number: 0 = ground, negative = basement, 1 = first floor up. Floors are ordered by it (array order when absent). */
  level?: number;
  /** Optional 1 to 3 character label for the level indicator. Default: G (level 0), B (-1), the number, else the first letter of the name. */
  short?: string;
}

/** A room shape: either an element of the floor SVG (svgId) or a polygon in SVG units ("x,y x,y ..."), matched to a home system room. */
export interface RoomMap {
  floorId?: string;
  svgId?: string;
  polygon?: string;
  /** Home system room name. Omit for a plain labelled room that has no home system room (no warning, no popover). */
  roomName?: string;
  /** Display name (editor, messages); defaults to roomName. */
  label?: string;
  roomId?: number;
}

export interface DeviceMap {
  kind: DeviceKind;
  /** Home system name (case-insensitive). */
  name: string;
  /** Optional room name to tell same-named items apart (scenes such as "All On" exist in several rooms). */
  room?: string;
  /** Fans only: name of the light that goes with this marker, when the host did not link one (`fan.lightId`). */
  light?: string;
  /** Lights only: 'strip' draws the light as a line (LED strip) instead of the bulb icon. */
  icon?: string;
  /** Strip lights: the far end, when there is no `points` list. */
  x2?: number;
  y2?: number;
  /** Strip lights: the vertices of the line in SVG units. */
  points?: [number, number][];
  /** Optional id override; wins over the name when it exists. Exports never write it. */
  id?: number;
  x: number;
  y: number;
  floorId: string;
}

export type OpeningType = 'door-exterior' | 'door-interior' | 'door-bifold' | 'door-garage' | 'window';
export const OPENING_TYPES: OpeningType[] = ['door-exterior', 'door-interior', 'door-bifold', 'door-garage', 'window'];

/** A door or window drawn on a floor, optionally linked to a security sensor (docs/FLOORPLAN.md, openings). Position is the centre of the opening in SVG units. */
export interface Opening {
  id: string; type: OpeningType; floorId: string;
  x: number; y: number;
  /** Degrees along the wall: 0 = the wall runs left to right. */
  angle: number;
  /** Width of the opening along the wall, in SVG units. */
  length: number;
  /** Name of the linked security sensor (case-insensitive, like devices). */
  sensor?: string;
  /** Entity id of the linked sensor (binary_sensor.front_door); wins over the name when the bus reports entity ids. */
  sensorEntity?: string;
  /** Name of the cover (garage door, gate or shade) in this opening, case-insensitive. */
  cover?: string;
  /** Entity id of that cover (cover.garage_door); wins over the name when the bus reports entity ids. */
  coverEntity?: string;
  /** Name of the door lock on this opening, case-insensitive. */
  lock?: string;
  /** Entity id of that lock (lock.front_door); wins over the name when the bus reports entity ids. */
  lockEntity?: string;
  label?: string;
  /** Doors: swing to the other side of the wall. */
  flip?: boolean;
}

export interface FloorPlanDoc { version: 1; floors: Floor[]; rooms: RoomMap[]; devices: DeviceMap[]; openings?: Opening[] }

export interface MatchedRoom { index: number; map: RoomMap; roomId: number | null }
export interface MatchedDevice {
  index: number; map: DeviceMap;
  /** Home system id of the matched light / media room / scene, or null. */
  id: number | null;
  /** why it has no match, when id is null */
  reason: string;
}
export interface Warning { kind: 'room' | 'device'; index: number; text: string }
