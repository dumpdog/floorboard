const clamp01 = (v: number) => Math.min(1, Math.max(0, v));
/** Vertical slider: top of the track = 1, bottom = 0. */
export function fractionVertical(clientY: number, top: number, height: number): number { return height <= 0 ? 0 : clamp01(1 - (clientY - top) / height); }
export function fractionHorizontal(clientX: number, left: number, width: number): number { return width <= 0 ? 0 : clamp01((clientX - left) / width); }
