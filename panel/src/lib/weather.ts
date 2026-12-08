import type { ForecastHour, Weather } from './protocol';

export const WEATHER_KEY = 'fb_weather';
export type WeatherShow = 'both' | 'hourly' | 'daily' | 'current';
/** Per-device options. `entity` is the weather entity name ('' = the first one the host reports). */
export interface WeatherPrefs { entity: string; show: WeatherShow }
export const defaultPrefs = (): WeatherPrefs => ({ entity: '', show: 'both' });

export function parsePrefs(raw: string | null | undefined): WeatherPrefs {
  const d = defaultPrefs();
  if (!raw) return d;
  try {
    const o = JSON.parse(raw) as Record<string, unknown>;
    return { entity: typeof o.entity === 'string' ? o.entity : '', show: o.show === 'hourly' || o.show === 'daily' || o.show === 'current' || o.show === 'both' ? o.show : d.show };
  } catch { return d; }
}

/** The chosen weather entity, or the first one when the choice is empty or no longer exists. */
export function pickWeather(list: Weather[], prefs: WeatherPrefs): Weather | undefined {
  return list.find((w) => w.name === prefs.entity) ?? list[0];
}

const LABELS: Record<string, string> = {
  sunny: 'Sunny', 'clear-night': 'Clear', partlycloudy: 'Partly cloudy', cloudy: 'Cloudy', rainy: 'Rain', pouring: 'Heavy rain', snowy: 'Snow',
  'snowy-rainy': 'Sleet', fog: 'Fog', hail: 'Hail', lightning: 'Thunder', 'lightning-rainy': 'Thunderstorm', windy: 'Windy', 'windy-variant': 'Windy and cloudy', exceptional: 'Exceptional',
};
export const KNOWN_CONDITIONS = Object.keys(LABELS);
export const conditionLabel = (c: string): string => LABELS[c] ?? (c === '' || c === 'unavailable' || c === 'unknown' ? 'No data' : c.charAt(0).toUpperCase() + c.slice(1).replace(/[-_]/g, ' '));
/** The icon key for a condition; anything unknown uses the plain cloud. */
export const conditionIcon = (c: string): string => (c in LABELS ? c : 'unknown');
/** A sunny condition at night looks like a moon: use this with the hour of the reading. */
export function iconAt(condition: string, iso: string | null, fallbackHour: number): string {
  const h = iso ? new Date(iso).getHours() : fallbackHour;
  const night = Number.isNaN(h) ? false : h >= 20 || h < 6;
  return condition === 'sunny' && night ? 'clear-night' : conditionIcon(condition);
}

/** "7°C", "7.1°C": the unit is HA's own string. */
export function fmtWeatherTemp(v: number | null | undefined, unit: string, decimals = 0): string {
  if (v === null || v === undefined || Number.isNaN(v)) return '--';
  const f = 10 ** decimals;
  return String(Math.round(v * f) / f) + (unit.startsWith('°') ? unit : '°' + unit);
}
/** Just the number and a degree sign, for dense rows. */
export const fmtDeg = (v: number | null | undefined): string => (v === null || v === undefined || Number.isNaN(v) ? '--' : String(Math.round(v)) + '°');

export const fmtValue = (v: number | null | undefined, unit: string): string => (v === null || v === undefined ? '--' : String(Math.round(v * 10) / 10) + (unit ? ' ' + unit : ''));

function sameDay(a: Date, b: Date): boolean { return a.getFullYear() === b.getFullYear() && a.getMonth() === b.getMonth() && a.getDate() === b.getDate(); }
/** "Today", "Tomorrow", else the short weekday. */
export function dayLabel(iso: string, now: Date): string {
  const d = new Date(iso); if (Number.isNaN(d.getTime())) return '';
  if (sameDay(d, now)) return 'Today';
  const t = new Date(now); t.setDate(t.getDate() + 1);
  if (sameDay(d, t)) return 'Tomorrow';
  return d.toLocaleDateString([], { weekday: 'short' });
}
export function hourLabel(iso: string): string {
  const d = new Date(iso); if (Number.isNaN(d.getTime())) return '';
  return String(d.getHours()).padStart(2, '0') + ':00';
}
/** The hours from the current one onwards (the host sends whatever HA has, which can start in the past). */
export function upcomingHours(h: ForecastHour[], now: Date, n = 24): ForecastHour[] {
  const from = now.getTime() - 60 * 60 * 1000;
  return h.filter((x) => { const t = new Date(x.time).getTime(); return Number.isNaN(t) || t >= from; }).slice(0, n);
}
export const popText = (p: number | null | undefined): string => (p === null || p === undefined || p < 5 ? '' : Math.round(p) + '%');
