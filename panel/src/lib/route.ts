export type Page = 'home' | 'room' | 'media' | 'status' | 'floorplan' | 'devices' | 'climate' | 'security';
export interface Route { page: Page; roomId?: number }

export function parseHash(h: string): Route {
  const m = /^#\/?(home|media|status|room|floorplan|devices|climate|security)(?:\/(\d+))?/.exec(h);
  if (!m) return { page: 'home' };
  if (m[1] === 'room') return m[2] ? { page: 'room', roomId: Number(m[2]) } : { page: 'home' };
  if (m[1] === 'floorplan') return { page: 'home' };   // the plan is the Home page now; old links keep working
  return { page: m[1] as Page };
}
