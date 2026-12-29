// Light colour (STATE-BUS v1.23): Kelvin and Home Assistant HS values as CSS colours, and the presets of the light popup.
import type { Light } from './protocol';

export type Rgb = [number, number, number];
type ColorLight = Pick<Light, 'on' | 'online' | 'colorModes' | 'kelvin' | 'kelvinMin' | 'kelvinMax' | 'hs' | 'effects'>;

export const KELVIN_MIN = 2000, KELVIN_MAX = 6500;

/** How a white looks on a screen, not its physical colour: the eye adapts, so 4000 K must read as a soft white. */
const WHITES: [number, Rgb][] = [
  [1500, [255, 138, 40]], [2000, [255, 164, 74]], [2700, [255, 196, 124]], [4000, [255, 233, 205]], [5500, [250, 246, 243]], [6500, [226, 236, 255]], [10000, [196, 216, 255]],
];
const clamp = (v: number, lo: number, hi: number) => Math.min(hi, Math.max(lo, v));
const css = (c: Rgb) => 'rgb(' + c.map((v) => Math.round(v)).join(', ') + ')';

function kelvinRgb(k: number): Rgb {
  const v = clamp(k, WHITES[0][0], WHITES[WHITES.length - 1][0]);
  const i = Math.max(1, WHITES.findIndex(([at]) => at >= v));
  const [k0, a] = WHITES[i - 1], [k1, b] = WHITES[i], f = (v - k0) / (k1 - k0);
  return [0, 1, 2].map((n) => a[n] + (b[n] - a[n]) * f) as Rgb;
}
/** Home Assistant HS is HSV at full value: saturation 0 is white. */
function hsRgb([h, s]: readonly [number, number]): Rgb {
  const hue = (((h % 360) + 360) % 360) / 60, sat = clamp(s, 0, 100) / 100;
  return [5, 3, 1].map((n) => { const k = (n + hue) % 6; return 255 * (1 - sat * clamp(Math.min(k, 4 - k), 0, 1)); }) as Rgb;
}

export function kelvinToCss(k: number): string { return css(kelvinRgb(k)); }
export function hsToCss(hs: readonly [number, number]): string { return css(hsRgb(hs)); }

/** Kelvin wins: Home Assistant also reports an approximate HS while a light is in white mode, but no Kelvin while it shows a colour. */
function tintRgb(l: Partial<ColorLight> | undefined): Rgb | null {
  if (!l || !l.on || l.online === false) return null;
  if (l.kelvin) return kelvinRgb(l.kelvin);
  return l.hs ? hsRgb(l.hs) : null;
}
/** The colour a light shows now; null (keep the default warm yellow) when it is off or reports none. */
export function lightTintCss(l: Partial<ColorLight> | undefined): string | null { const c = tintRgb(l); return c && css(c); }
/** The same colour, darkened when it is too pale to be seen on the light theme's plan. */
export function lightTintInkCss(l: Partial<ColorLight> | undefined): string | null {
  const c = tintRgb(l); if (!c) return null;
  const lum = (0.299 * c[0] + 0.587 * c[1] + 0.114 * c[2]) / 255, f = lum > 0.5 ? 0.5 / lum : 1;
  return css(c.map((v) => v * f) as Rgb);
}

export function hasLightColor(l: Pick<Light, 'colorModes' | 'effects'>): boolean { return (l.colorModes?.length ?? 0) > 0 || (l.effects?.length ?? 0) > 0; }

export type ColorTab = 'white' | 'colour' | 'effects';
export const TAB_LABEL: Record<ColorTab, string> = { white: 'White', colour: 'Colour', effects: 'Effects' };
export function colorTabs(l: Pick<Light, 'colorModes' | 'effects'>): ColorTab[] {
  const t: ColorTab[] = [];
  if (l.colorModes?.includes('ct')) t.push('white');
  if (l.colorModes?.includes('hs')) t.push('colour');
  if ((l.effects?.length ?? 0) > 0) t.push('effects');
  return t;
}
/** The tab that shows what the light does now: Colour for a light that shows one, else the first. */
export function defaultTab(l: Pick<Light, 'colorModes' | 'effects' | 'kelvin' | 'hs'>): ColorTab {
  const t = colorTabs(l);
  return !l.kelvin && l.hs && t.includes('colour') ? 'colour' : t[0];
}

export function kelvinRange(l: Pick<Light, 'kelvinMin' | 'kelvinMax'>): [number, number] {
  const lo = l.kelvinMin ?? KELVIN_MIN, hi = l.kelvinMax ?? KELVIN_MAX;
  return lo < hi ? [lo, hi] : [KELVIN_MIN, KELVIN_MAX];
}
/** Slider fraction to Kelvin in steps of 50, never outside the range. */
export function fractionToKelvin(f: number, [lo, hi]: [number, number]): number { return clamp(Math.round((lo + clamp(f, 0, 1) * (hi - lo)) / 50) * 50, lo, hi); }
export function kelvinToFraction(k: number, [lo, hi]: [number, number]): number { return clamp((k - lo) / (hi - lo), 0, 1); }

export interface WhitePreset { name: string; kelvin: number }
const WHITE_PRESETS: WhitePreset[] = [
  { name: 'Candle', kelvin: 2200 }, { name: 'Warm', kelvin: 2700 }, { name: 'Neutral', kelvin: 4000 }, { name: 'Daylight', kelvin: 5500 }, { name: 'Cool', kelvin: 6500 },
];
export function whitePresets(l: Pick<Light, 'kelvinMin' | 'kelvinMax'>): WhitePreset[] { const [lo, hi] = kelvinRange(l); return WHITE_PRESETS.filter((p) => p.kelvin >= lo && p.kelvin <= hi); }
/** Lights round Kelvin to their own steps (often mireds), so a preset counts as active when it is close. */
export function sameKelvin(a: number | null | undefined, b: number): boolean { return !!a && Math.abs(a - b) <= 60; }

export interface ColorSwatch { name: string; hs: [number, number] }
export const COLOR_SWATCHES: ColorSwatch[] = [
  { name: 'Red', hs: [0, 100] }, { name: 'Orange', hs: [24, 100] }, { name: 'Amber', hs: [42, 100] }, { name: 'Green', hs: [125, 90] },
  { name: 'Teal', hs: [172, 90] }, { name: 'Blue', hs: [218, 95] }, { name: 'Indigo', hs: [255, 85] }, { name: 'Pink', hs: [325, 65] },
];
export function sameHs(a: readonly [number, number] | null | undefined, b: readonly [number, number]): boolean {
  if (!a) return false;
  const d = Math.abs(a[0] - b[0]) % 360;
  return Math.min(d, 360 - d) <= 4 && Math.abs(a[1] - b[1]) <= 4;
}
