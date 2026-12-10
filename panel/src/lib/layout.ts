import type { FormFactor } from './formfactor';

/** Tablet layouts: where the navigation sits. Only the `tablet` form factor uses them; phones and foldables always use the bottom bar of their own. */
export type TabletLayout = 'sidebar' | 'top' | 'bottom';
/** What the side panel shows while no room is selected. */
export type SidePanelMode = 'auto' | 'weather' | 'media' | 'both' | 'none';
export interface TabletPrefs { layout: TabletLayout; sidePanel: SidePanelMode }

/** localStorage key (per device): `{"layout":"top","sidePanel":"auto"}` */
export const TABLET_KEY = 'fb_tablet';
export const DEFAULT_TABLET: TabletPrefs = { layout: 'sidebar', sidePanel: 'auto' };

export const LAYOUTS: readonly TabletLayout[] = ['sidebar', 'top', 'bottom'];
export const SIDE_PANEL_MODES: readonly SidePanelMode[] = ['auto', 'weather', 'media', 'both', 'none'];

export const parseLayout = (v: unknown): TabletLayout | null => (v === 'sidebar' || v === 'top' || v === 'bottom' ? v : null);
export const parseSidePanel = (v: unknown): SidePanelMode | null => (v === 'auto' || v === 'weather' || v === 'media' || v === 'both' || v === 'none' ? v : null);

/** Stored choices; anything unreadable falls back to the defaults field by field. */
export function parseTabletPrefs(raw: string | null | undefined): TabletPrefs {
  if (!raw) return { ...DEFAULT_TABLET };
  try {
    const o = JSON.parse(raw) as Record<string, unknown>;
    return { layout: parseLayout(o.layout) ?? DEFAULT_TABLET.layout, sidePanel: parseSidePanel(o.sidePanel) ?? DEFAULT_TABLET.sidePanel };
  } catch { return { ...DEFAULT_TABLET }; }
}

/** The layout in force: `?layout=` wins over the stored choice; every form factor except the tablet is "sidebar" (meaning: not applicable). */
export function resolveLayout(form: FormFactor, param: string | null | undefined, stored: TabletLayout, nativeNav = false): TabletLayout {
  if (form !== 'tablet') return 'sidebar';
  if (nativeNav) return 'top';   // the app draws the navigation: the plan with side panels, whatever was stored
  return parseLayout(param) ?? stored;
}

/** `home` = what is playing, then the room last controlled. */
export type PanelContent = 'home' | 'weather' | 'media' | 'both' | 'none';

/** Side panel content with no room selected. Auto: music when a player is playing, else the weather. */
export function idlePanelContent(mode: SidePanelMode, have: { weather: boolean; playing: boolean; player: boolean; room?: boolean }): PanelContent {
  switch (mode) {
    case 'none': return 'none';
    case 'weather': return have.weather ? 'weather' : 'none';
    case 'media': return have.player ? 'media' : 'none';
    case 'both': return have.weather && have.player ? 'both' : have.weather ? 'weather' : have.player ? 'media' : 'none';
    default: return have.room ? 'home' : have.playing ? 'media' : have.weather ? 'weather' : 'none';
  }
}

export type SideSlot = 'none' | 'idle' | 'room' | 'room-left' | 'room-right';
/** Width of the row (CSS px) from which a selected room gets two columns, one on each side of the plan. */
export const TWO_COLUMN_MIN = 1180;

/**
 * What the left and right side panels show. Collapsed: nothing. A room is selected: with enough width and both kinds of controls the thermostat and
 * media sit on the left and the lights and scenes on the right, else one right column holds everything. No room: the idle content on the right.
 */
export function planSidePanels(o: { width: number; roomSelected: boolean; roomHasLeft: boolean; roomHasRight: boolean; idle: PanelContent; collapsed: boolean }): { left: SideSlot; right: SideSlot } {
  if (o.collapsed) return { left: 'none', right: 'none' };
  if (!o.roomSelected) return { left: 'none', right: o.idle === 'none' ? 'none' : 'idle' };
  if (o.width >= TWO_COLUMN_MIN && o.roomHasLeft && o.roomHasRight) return { left: 'room-left', right: 'room-right' };
  return { left: 'none', right: 'room' };
}
