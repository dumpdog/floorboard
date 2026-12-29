import { parseDeviceFilter, type DeviceFilter } from './devices-filter';

export type Page = 'home' | 'room' | 'media' | 'status' | 'floorplan' | 'devices' | 'climate' | 'security';
export interface Route {
  page: Page; roomId?: number;
  /** `#/home?floor=<id>`: open the plan on that floor */
  floor?: string;
  /** `#/devices?type=locks`: show one kind of device */
  type?: DeviceFilter;
}

export function parseHash(h: string): Route {
  const m = /^#\/?(home|media|status|room|floorplan|devices|climate|security)(?:\/(\d+))?(?:\?(.*))?/.exec(h);
  if (!m) return { page: 'home' };
  const query = new URLSearchParams(m[3] ?? '');
  const floor = query.get('floor') || undefined;
  if (m[1] === 'room') return m[2] ? { page: 'room', roomId: Number(m[2]) } : { page: 'home' };
  if (m[1] === 'floorplan') return floor ? { page: 'home', floor } : { page: 'home' };   // the plan is the Home page now; old links keep working
  if (m[1] === 'home' && floor) return { page: 'home', floor };
  const type = m[1] === 'devices' ? parseDeviceFilter(query.get('type')) : null;
  if (type) return { page: 'devices', type };
  return { page: m[1] as Page };
}
