import type { Light, MediaRoom, Player } from '../protocol';

const clamp01 = (v: number) => Math.min(1, Math.max(0, v));

/** Warm tint of a room from its lights: 0 when nothing is on, else 0.15 + 0.45 * max level. */
export function roomTint(lights: Pick<Light, 'on' | 'level' | 'online'>[]): number {
  let max = -1;
  for (const l of lights) if (l.online && l.on) max = Math.max(max, clamp01(l.level));
  return max < 0 ? 0 : Math.round((0.15 + 0.45 * max) * 1000) / 1000;
}

/** Highest level of the lights that are on in a room, 0..1; -1 when none is on (no glow). */
export function roomLevel(lights: Pick<Light, 'on' | 'level' | 'online'>[]): number {
  let max = -1;
  for (const l of lights) if (l.online && l.on) max = Math.max(max, clamp01(l.level));
  return max;
}

/** The outline of a plan shape as plain attributes, so the glow can be redrawn over it. Rect, polygon, polyline and path only. */
export interface ShapeGeom { tag: 'polygon' | 'rect' | 'path'; attrs: Record<string, string> }
export function shapeGeom(el: { tagName: string; getAttribute(n: string): string | null }): ShapeGeom | null {
  const tag = el.tagName.toLowerCase();
  const pick = (names: string[]) => { const a: Record<string, string> = {}; for (const n of names) { const v = el.getAttribute(n); if (v !== null) a[n] = v; } return a; };
  if (tag === 'polygon') { const a = pick(['points']); return a.points ? { tag: 'polygon', attrs: a } : null; }
  if (tag === 'path') { const a = pick(['d']); return a.d ? { tag: 'path', attrs: a } : null; }
  if (tag === 'rect') { const a = pick(['x', 'y', 'width', 'height', 'rx']); return a.width && a.height ? { tag: 'rect', attrs: a } : null; }
  return null;
}

/** Glow opacity of one light icon: 0 when off, else 0.3 + 0.7 * level. */
export function lightGlow(l: Pick<Light, 'on' | 'level' | 'online'> | undefined): number {
  if (!l || !l.online || !l.on) return 0;
  return Math.round((0.3 + 0.7 * clamp01(l.level)) * 1000) / 1000;
}

export type LockLook = 'locked' | 'unlocked' | 'jammed' | 'unknown';
/** The shape of a lock marker. Anything on its way (locking, unlocking) is not locked yet, so it shows the open padlock. */
export function lockLook(l: { online: boolean; state: string } | undefined): LockLook {
  if (!l || !l.online) return 'unknown';
  if (l.state === 'locked' || l.state === 'jammed') return l.state;
  return ['unlocked', 'locking', 'unlocking', 'open', 'opening'].includes(l.state) ? 'unlocked' : 'unknown';
}

export type MediaIndicator = 'off' | 'on' | 'playing';

export function mediaIndicator(m: MediaRoom | undefined, players: Pick<Player, 'id' | 'state'>[]): MediaIndicator {
  if (!m || m.power !== 'on') return 'off';
  const pid = m.sources.find((s) => s.id === m.sourceId)?.playerId;
  if (pid && players.find((p) => p.id === pid)?.state === 'playing') return 'playing';
  return 'on';
}

export function chipWidth(label: string): number { return Math.max(60, label.length * 9 + 28); }
