// Wall display mode: the clock screensaver, the night dim and the PIN lock of the settings. Pure functions and the per-device storage, no DOM.
import type { Alarm } from './protocol';
import type { Popup } from './ui.svelte';

export const WALL_KEY = 'fb_wall_display';
export const IDLE_CHOICES = [1, 2, 5, 10, 15] as const;
export const DIM_MIN = 0.2, DIM_MAX = 0.85;
/** While somebody uses the panel at night the dim is only this part of the chosen level, so controls stay readable. */
export const AWAKE_DIM_FACTOR = 0.6;
/** Unlocked settings lock again after this long without input. */
export const RELOCK_MS = 10 * 60_000;
export const DRIFT_PX = 24;

export interface WallDisplayPrefs {
  enabled: boolean;
  idleMinutes: number;
  showWeather: boolean;
  showMedia: boolean;
  dimEnabled: boolean;
  /** "HH:MM", 24 hours */
  dimStart: string;
  dimEnd: string;
  dimOpacity: number;
  lockSettings: boolean;
}
export const defaultWallPrefs = (): WallDisplayPrefs => ({
  enabled: false, idleMinutes: 5, showWeather: true, showMedia: true,
  dimEnabled: false, dimStart: '22:00', dimEnd: '07:00', dimOpacity: 0.55, lockSettings: false,
});

/** Minutes since midnight, or null when it is not a valid "HH:MM". */
export function parseHHMM(v: unknown): number | null {
  const m = typeof v === 'string' ? /^([01]\d|2[0-3]):([0-5]\d)$/.exec(v) : null;
  return m ? Number(m[1]) * 60 + Number(m[2]) : null;
}

const finite = (v: unknown): v is number => typeof v === 'number' && Number.isFinite(v);

export function parseWallPrefs(raw: string | null | undefined): WallDisplayPrefs {
  const d = defaultWallPrefs();
  if (!raw) return d;
  let o: Record<string, unknown>;
  try { o = JSON.parse(raw) as Record<string, unknown>; } catch { return d; }
  if (typeof o !== 'object' || o === null) return d;
  const bool = (v: unknown, def: boolean) => (typeof v === 'boolean' ? v : def);
  const time = (v: unknown, def: string) => (parseHHMM(v) === null ? def : (v as string));
  const idle = o.idleMinutes, dim = o.dimOpacity;
  return {
    enabled: bool(o.enabled, d.enabled),
    idleMinutes: finite(idle) ? IDLE_CHOICES.reduce<number>((a, b) => (Math.abs(b - idle) < Math.abs(a - idle) ? b : a), IDLE_CHOICES[0]) : d.idleMinutes,
    showWeather: bool(o.showWeather, d.showWeather),
    showMedia: bool(o.showMedia, d.showMedia),
    dimEnabled: bool(o.dimEnabled, d.dimEnabled),
    dimStart: time(o.dimStart, d.dimStart),
    dimEnd: time(o.dimEnd, d.dimEnd),
    dimOpacity: finite(dim) ? Math.min(DIM_MAX, Math.max(DIM_MIN, dim)) : d.dimOpacity,
    lockSettings: bool(o.lockSettings, d.lockSettings),
  };
}

export function saveWallPrefs(p: WallDisplayPrefs): void {
  try { localStorage.setItem(WALL_KEY, JSON.stringify(p)); } catch { /* storage may be blocked */ }
}

/** From the start minute up to, but not including, the end minute; an end before the start runs past midnight. Equal or invalid times: never. */
export function isInDimWindow(now: Date, startHHMM: string, endHHMM: string): boolean {
  const s = parseHHMM(startHHMM), e = parseHHMM(endHHMM);
  if (s === null || e === null || s === e) return false;
  const t = now.getHours() * 60 + now.getMinutes();
  return s < e ? t >= s && t < e : t >= s || t < e;
}

/** Opacity of the dim overlay: 0 outside the window, the full level behind the screensaver, less while the panel is in use. */
export function dimLevel(p: WallDisplayPrefs, now: Date, asleep: boolean): number {
  if (!p.dimEnabled || !isInDimWindow(now, p.dimStart, p.dimEnd)) return 0;
  return asleep ? p.dimOpacity : p.dimOpacity * AWAKE_DIM_FACTOR;
}

const URGENT = ['triggered', 'pending', 'arming', 'disarming'];
const SECURITY_POPUPS = ['keypad', 'lock', 'cover'];
/** True while the screensaver must not cover the panel: an alarm needs attention, or somebody is at a keypad, lock or cover popup. */
export function shouldBlockScreensaver(alarms: Pick<Alarm, 'state'>[], popup: Popup): boolean {
  return alarms.some((a) => URGENT.includes(a.state)) || (popup !== null && SECURITY_POPUPS.includes(popup.t));
}

/** Where the clock sits in a given minute: a slow loop within DRIFT_PX of the centre. Stays in the centre in low-power mode. */
export function burnInOffset(minuteTick: number, lowPower = false): { x: number; y: number } {
  if (lowPower || !Number.isFinite(minuteTick)) return { x: 0, y: 0 };
  const at = (period: number) => Math.round(DRIFT_PX * Math.sin(((minuteTick % period) / period) * 2 * Math.PI)) + 0;   // + 0: no negative zero
  return { x: at(37), y: at(23) };
}
