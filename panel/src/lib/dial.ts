/** Geometry of the thermostat dial: a 270 degree ring (gap at the bottom), angles in degrees clockwise from the +x axis (SVG, y down). */
export const START = 135;
export const SWEEP = 270;

export interface Pt { x: number; y: number }
const clamp = (v: number, lo: number, hi: number) => Math.min(hi, Math.max(lo, v));

/** The thermostat's own limits when it reports both, else a usual range for the units. */
export function dialRange(units: 'F' | 'C', min?: number | null, max?: number | null): { min: number; max: number } {
  if (typeof min === 'number' && typeof max === 'number' && min < max) return { min, max };
  return units === 'F' ? { min: 50, max: 90 } : { min: 10, max: 32 };
}

export function valueToAngle(v: number, min: number, max: number): number { return START + SWEEP * clamp((v - min) / (max - min), 0, 1); }

export function polar(cx: number, cy: number, r: number, deg: number): Pt {
  const a = (deg * Math.PI) / 180;
  return { x: cx + r * Math.cos(a), y: cy + r * Math.sin(a) };
}

export function arcPath(cx: number, cy: number, r: number, a0: number, a1: number): string {
  const p0 = polar(cx, cy, r, a0), p1 = polar(cx, cy, r, a1);
  const f = (n: number) => Math.round(n * 100) / 100;
  return 'M' + f(p0.x) + ' ' + f(p0.y) + ' A' + r + ' ' + r + ' 0 ' + (a1 - a0 > 180 ? 1 : 0) + ' 1 ' + f(p1.x) + ' ' + f(p1.y);
}

/** A touch at (x, y) around the centre to a setpoint, rounded to `step`. A touch in the gap snaps to the nearer end. */
export function pointToValue(cx: number, cy: number, x: number, y: number, min: number, max: number, step: number): number {
  let deg = (Math.atan2(y - cy, x - cx) * 180) / Math.PI;
  deg = ((deg % 360) + 360) % 360;
  let rel = (deg - START + 360) % 360;
  if (rel > SWEEP) rel = rel - SWEEP > (360 - SWEEP) / 2 ? 0 : SWEEP;
  const raw = min + (rel / SWEEP) * (max - min);
  const s = step > 0 ? step : 1;
  return clamp(Math.round(Math.round(raw / s) * s * 100) / 100, min, max);
}

/** "20.3" -> { whole: "20", frac: "3" }; "69" -> { whole: "69", frac: "" }; null -> "--". */
export function splitTemp(v: number | null | undefined): { whole: string; frac: string } {
  if (v === null || v === undefined || Number.isNaN(v)) return { whole: '--', frac: '' };
  const r = Math.round(v * 10) / 10;
  const [w, f] = r.toString().split('.');
  return { whole: w, frac: f ?? '' };
}
