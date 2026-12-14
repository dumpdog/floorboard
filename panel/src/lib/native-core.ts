// Pure parts of the native shell bridge (docs/NATIVE-BRIDGE.md): message building, deduplication and the fold maths. No DOM, no stores.
import type { NavItem } from './nav';
import type { SecurityLevel } from './security';

export type IosNavMode = 'native' | 'panel';
export const IOS_NAV_KEY = 'fb_ios_nav';
export const DEFAULT_IOS_NAV: IosNavMode = 'native';

/** Parses an iOS navigation mode case-insensitively after trimming whitespace; returns null for anything else. */
export const parseIosNav = (v: unknown): IosNavMode | null => {
  if (typeof v !== 'string') return null;
  const s = v.trim().toLowerCase();
  return s === 'native' || s === 'panel' ? s : null;
};

/** Effective iOS navigation mode: query param > localStorage > default ('native'). */
export const resolveIosNav = (param: string | null | undefined, stored: string | null | undefined): IosNavMode =>
  parseIosNav(param) ?? parseIosNav(stored) ?? DEFAULT_IOS_NAV;

export interface Rect { x: number; y: number; w: number; h: number }
export type FoldAxis = 'vertical' | 'horizontal';
export interface Fold extends Rect { axis: FoldAxis; active: boolean }
export interface NativeLayout { fold: Fold | null }
export interface NativeInfo { platform?: string; bridge?: number; nav?: boolean; layout?: NativeLayout }

export type TabBadge = 'armed' | 'triggered' | 'changing';
export interface TabItem { id: string; title: string; icon: string; badge?: TabBadge }
export type NativeMessage =
  | { type: 'tabs'; items: TabItem[]; selected: string | null }
  | { type: 'toolbar'; title: string; items: ToolbarItem[] }
  | { type: 'modal'; open: boolean }
  | { type: 'theme'; dark: boolean };
export interface ToolbarItem { id: 'scenes' | 'status'; title: string; icon: string; on?: boolean; badge?: boolean }

const num = (v: unknown): v is number => typeof v === 'number' && Number.isFinite(v);

/** A fold from untrusted input, or null. Only `active` folds are used, an empty rect is NOT a signal (the contract). */
export function parseFold(v: unknown): Fold | null {
  const f = v as Partial<Fold> | null | undefined;
  if (!f || typeof f !== 'object') return null;
  if (!num(f.x) || !num(f.y) || !num(f.w) || !num(f.h)) return null;
  if (f.axis !== 'vertical' && f.axis !== 'horizontal') return null;
  return { x: f.x, y: f.y, w: f.w, h: f.h, axis: f.axis, active: f.active === true };
}
export const parseLayoutInfo = (v: unknown): NativeLayout => ({ fold: parseFold((v as { fold?: unknown } | null | undefined)?.fold) });
/** The fold that changes the layout: only an active one. */
export const activeFold = (l: NativeLayout | null | undefined): Fold | null => (l?.fold && l.fold.active ? l.fold : null);

// ---- messages ----

const BADGE: Partial<Record<SecurityLevel, TabBadge>> = { armed: 'armed', triggered: 'triggered', busy: 'changing' };

/** Tab bar items from the panel's own nav logic; the Security alarm state becomes the badge. `page` is the current page, status has no tab. */
/** The iOS side keeps at most 6 tabs and 6 toolbar items with titles up to 60 characters, and ignores 'tabs' without items. */
export const MAX_ITEMS = 6, MAX_TITLE = 60;
const clip = (t: string) => (t.length > MAX_TITLE ? t.slice(0, MAX_TITLE) : t);

export function tabsMessage(items: NavItem[], page: string, security: SecurityLevel): NativeMessage {
  const home = page === 'home' || page === 'room' || page === 'floorplan';
  const current = home ? 'home' : page;
  const tabs: TabItem[] = items.slice(0, MAX_ITEMS).map((i) => {
    const t: TabItem = { id: i.page, title: clip(i.label), icon: i.icon };
    const b = i.page === 'security' ? BADGE[security] : undefined;
    if (b) t.badge = b;
    return t;
  });
  return { type: 'tabs', items: tabs, selected: tabs.some((t) => t.id === current) ? current : null };
}

export const PAGE_TITLES: Record<string, string> = { home: 'Home', devices: 'Devices', media: 'Media', climate: 'Climate', security: 'Security', status: 'Status' };
export const pageTitle = (page: string): string => PAGE_TITLES[page === 'room' || page === 'floorplan' ? 'home' : page] ?? 'Floorboard';

/** The two round buttons of the panel: the Scenes popup and the Status page toggle (badge: the host is unreachable). */
export function toolbarMessage(page: string, online: boolean): NativeMessage {
  const status: ToolbarItem = { id: 'status', title: 'Status', icon: 'status', on: page === 'status' };
  if (!online) status.badge = true;
  return { type: 'toolbar', title: clip(pageTitle(page)), items: [{ id: 'scenes', title: 'Scenes', icon: 'scene' }, status] };
}

/** Posts a message only when it differs from the last one of its type. In memory only: every page load starts from scratch, as the app expects. */
export class Poster {
  private last = new Map<string, string>();
  constructor(private readonly post: (m: NativeMessage) => void) {}
  send(m: NativeMessage): boolean {
    if (m.type === 'tabs' && m.items.length === 0) return false;
    const s = JSON.stringify(m);
    if (this.last.get(m.type) === s) return false;
    this.last.set(m.type, s);
    this.post(m);
    return true;
  }
}

// ---- fold maths (CSS px, viewport coordinates) ----

export interface FoldPages { first: Rect; gap: Rect; second: Rect }

/** The two pages and the fold between them for a viewport: vertical = left | right, horizontal = top / bottom. Sizes never go negative. */
export function foldPages(viewport: { w: number; h: number }, fold: Fold): FoldPages {
  if (fold.axis === 'vertical') {
    const a = Math.min(viewport.w, Math.max(0, fold.x)), b = Math.min(viewport.w, Math.max(a, fold.x + fold.w));
    return { first: { x: 0, y: 0, w: a, h: viewport.h }, gap: { x: a, y: 0, w: b - a, h: viewport.h }, second: { x: b, y: 0, w: viewport.w - b, h: viewport.h } };
  }
  const a = Math.min(viewport.h, Math.max(0, fold.y)), b = Math.min(viewport.h, Math.max(a, fold.y + fold.h));
  return { first: { x: 0, y: 0, w: viewport.w, h: a }, gap: { x: 0, y: a, w: viewport.w, h: b - a }, second: { x: 0, y: b, w: viewport.w, h: viewport.h - b } };
}

export interface FoldTracks { first: number; gap: number; second: number }

/**
 * Track sizes along the fold axis for a box (its viewport rect): how much of the box is on the first page, under the fold, and on the second page.
 * Used for grid tracks, so a box that starts after the viewport edge (padding, safe area) still lines up with the fold.
 */
export function foldTracks(box: Rect, fold: Fold): FoldTracks {
  const v = fold.axis === 'vertical';
  const start = v ? box.x : box.y, size = v ? box.w : box.h;
  const f0 = v ? fold.x : fold.y, f1 = f0 + (v ? fold.w : fold.h);
  const a = Math.min(size, Math.max(0, f0 - start));
  const b = Math.min(size, Math.max(a, f1 - start));
  return { first: round(a), gap: round(b - a), second: round(size - b) };
}
const round = (n: number) => Math.round(n * 100) / 100;

/** The page a popup goes on: always the second one (right page of a vertical fold, below a horizontal one), never across the fold. */
export function popupPage(fold: Fold | null): { page: 'second'; inset: 'left' | 'top'; offset: number } | null {
  if (!fold) return null;
  return fold.axis === 'vertical' ? { page: 'second', inset: 'left', offset: fold.x + fold.w } : { page: 'second', inset: 'top', offset: fold.y + fold.h };
}

/** True when two rects overlap by more than `eps` px on both axes. */
export function intersects(a: Rect, b: Rect, eps = 0.5): boolean {
  return a.x < b.x + b.w - eps && b.x < a.x + a.w - eps && a.y < b.y + b.h - eps && b.y < a.y + a.h - eps;
}
