// Pan/zoom math for the floor plan. A view is {s, x, y}: content point c maps to viewport point c*s + (x, y).
export interface View { s: number; x: number; y: number }
export const MIN_SCALE = 1;
export const MAX_SCALE = 6;
export const HOME: View = { s: 1, x: 0, y: 0 };

const clamp = (v: number, lo: number, hi: number) => Math.min(hi, Math.max(lo, v));

/** Keep the scale in range and the content covering the viewport (no empty edge). */
export function clampView(v: View, vw: number, vh: number): View {
  const s = clamp(v.s, MIN_SCALE, MAX_SCALE);
  return { s, x: clamp(v.x, vw - vw * s, 0), y: clamp(v.y, vh - vh * s, 0) };
}

export function panBy(v: View, dx: number, dy: number, vw: number, vh: number): View {
  return clampView({ s: v.s, x: v.x + dx, y: v.y + dy }, vw, vh);
}

/** Zoom by `factor` keeping the viewport point (cx, cy) fixed. */
export function zoomAt(v: View, cx: number, cy: number, factor: number, vw: number, vh: number): View {
  const s = clamp(v.s * factor, MIN_SCALE, MAX_SCALE);
  const k = s / v.s;
  return clampView({ s, x: cx - (cx - v.x) * k, y: cy - (cy - v.y) * k }, vw, vh);
}

export interface Pt { x: number; y: number }
export const dist = (a: Pt, b: Pt) => Math.hypot(a.x - b.x, a.y - b.y);
export const mid = (a: Pt, b: Pt): Pt => ({ x: (a.x + b.x) / 2, y: (a.y + b.y) / 2 });

/** Pinch: the content point under the start midpoint stays under the current midpoint, scale follows the finger distance. */
export function pinch(start: View, startMid: Pt, startDist: number, curMid: Pt, curDist: number, vw: number, vh: number): View {
  const s = clamp(start.s * (startDist > 0 ? curDist / startDist : 1), MIN_SCALE, MAX_SCALE);
  const cx = (startMid.x - start.x) / start.s, cy = (startMid.y - start.y) / start.s;
  return clampView({ s, x: curMid.x - cx * s, y: curMid.y - cy * s }, vw, vh);
}

/** Viewport point to content point (the unscaled, untranslated wrapper). */
export function toContent(v: View, px: number, py: number): Pt { return { x: (px - v.x) / v.s, y: (py - v.y) / v.s }; }

export function parseViewBox(vb: string): { x: number; y: number; w: number; h: number } {
  const n = vb.trim().split(/[\s,]+/).map(Number);
  return n.length === 4 && n.every(Number.isFinite) && n[2] > 0 && n[3] > 0 ? { x: n[0], y: n[1], w: n[2], h: n[3] } : { x: 0, y: 0, w: 1000, h: 640 };
}

/** Content point (wrapper size vw x vh, SVG fitted with "meet", centred) to SVG units. */
export function contentToSvg(c: Pt, vw: number, vh: number, vb: string): Pt {
  const b = parseViewBox(vb);
  const f = Math.min(vw / b.w, vh / b.h);
  const ox = (vw - b.w * f) / 2, oy = (vh - b.h * f) / 2;
  return { x: b.x + (c.x - ox) / f, y: b.y + (c.y - oy) / f };
}
