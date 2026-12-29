// The category filter of the Devices page: which categories the home has, what each room shows, and which one is selected. Pure functions, no DOM.
import type { ModelData } from './model';
import type { Room } from './protocol';

export type DeviceCategory = 'lights' | 'shades' | 'climate' | 'media' | 'locks' | 'fans' | 'switches' | 'actions';
export type DeviceFilter = 'all' | DeviceCategory;

/** localStorage key (per device): the last filter the user picked. */
export const DEVICES_FILTER_KEY = 'fb_devices_filter';

type Table = 'lights' | 'covers' | 'thermostats' | 'media' | 'locks' | 'fans' | 'switches' | 'scenes';
const CATEGORIES: readonly { id: DeviceCategory; label: string; icon: string; table: Table }[] = [
  { id: 'lights', label: 'Lights', icon: 'bulb', table: 'lights' },
  { id: 'shades', label: 'Shades', icon: 'shade', table: 'covers' },
  { id: 'climate', label: 'Climate', icon: 'thermo', table: 'thermostats' },
  { id: 'media', label: 'Media', icon: 'speaker', table: 'media' },
  { id: 'locks', label: 'Locks', icon: 'lock', table: 'locks' },
  { id: 'fans', label: 'Fans', icon: 'fan', table: 'fans' },
  { id: 'switches', label: 'Switches', icon: 'plug', table: 'switches' },
  { id: 'actions', label: 'Actions', icon: 'scene', table: 'scenes' },
];

/** A known filter name, else null. */
export function parseDeviceFilter(v: string | null | undefined): DeviceFilter | null {
  return v === 'all' || CATEGORIES.some((c) => c.id === v) ? (v as DeviceFilter) : null;
}

export type DeviceSection = { room: Room; count: number } & Pick<ModelData, Table>;

/** One section per room with the devices of the chosen category; rooms with nothing to show are left out. */
export function deviceSections(m: ModelData, filter: DeviceFilter = 'all'): DeviceSection[] {
  return m.rooms.map((room) => {
    const pick = <T extends { roomId: number }>(table: Table, list: T[]): T[] =>
      filter === 'all' || CATEGORIES.some((c) => c.id === filter && c.table === table) ? list.filter((x) => x.roomId === room.id) : [];
    const s = {
      lights: pick('lights', m.lights), covers: pick('covers', m.covers), thermostats: pick('thermostats', m.thermostats), media: pick('media', m.media),
      locks: pick('locks', m.locks), fans: pick('fans', m.fans), switches: pick('switches', m.switches), scenes: pick('scenes', m.scenes),
    };
    return { room, count: Object.values(s).reduce((n, list) => n + list.length, 0), ...s };
  }).filter((s) => s.count > 0);
}

export interface FilterChip { id: DeviceFilter; label: string; icon: string; count: number }

/** The categories this home has, with "All" first when there are at least two. Only devices the page can show count: those in a known room. */
export function availableFilters(m: ModelData): FilterChip[] {
  const rooms = new Set(m.rooms.map((r) => r.id));
  const chips: FilterChip[] = CATEGORIES
    .map(({ id, label, icon, table }) => ({ id, label, icon, count: (m[table] as { roomId: number }[]).filter((x) => rooms.has(x.roomId)).length }))
    .filter((c) => c.count > 0);
  return chips.length < 2 ? chips : [{ id: 'all', label: 'All', icon: 'grid', count: chips.reduce((n, c) => n + c.count, 0) }, ...chips];
}

/** `?type=` wins over the stored choice; a category this home does not have shows everything. */
export function resolveDeviceFilter(fromUrl: string | null | undefined, stored: string | null | undefined, available: readonly Pick<FilterChip, 'id'>[]): DeviceFilter {
  const want = parseDeviceFilter(fromUrl) ?? parseDeviceFilter(stored) ?? 'all';
  return available.some((c) => c.id === want) ? want : 'all';
}
