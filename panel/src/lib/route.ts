export type Page = 'home' | 'room' | 'media' | 'status' | 'floorplan' | 'devices' | 'climate' | 'security';
export interface Route { page: Page; roomId?: number; /** `#/home?floor=<id>`: open the plan on that floor */ floor?: string }

export function parseHash(h: string): Route {
  const m = /^#\/?(home|media|status|room|floorplan|devices|climate|security)(?:\/(\d+))?(?:\?(.*))?/.exec(h);
  if (!m) return { page: 'home' };
  const floor = new URLSearchParams(m[3] ?? '').get('floor') || undefined;
  if (m[1] === 'room') return m[2] ? { page: 'room', roomId: Number(m[2]) } : { page: 'home' };
  if (m[1] === 'floorplan') return floor ? { page: 'home', floor } : { page: 'home' };   // the plan is the Home page now; old links keep working
  if (m[1] === 'home' && floor) return { page: 'home', floor };
  return { page: m[1] as Page };
}
