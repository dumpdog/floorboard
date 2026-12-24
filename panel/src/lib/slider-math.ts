const clamp01 = (v: number) => Math.min(1, Math.max(0, v));
/** Vertical slider: top of the track = 1, bottom = 0. */
export function fractionVertical(clientY: number, top: number, height: number): number { return height <= 0 ? 0 : clamp01(1 - (clientY - top) / height); }
/** Stepped slider: the step (1/steps .. 1) whose band holds the fraction; the bottom 8% is 0. Without steps the fraction is unchanged. */
export function snapFraction(v: number, steps: number): number { return steps <= 0 ? v : v < 0.08 ? 0 : Math.min(steps, Math.ceil(v * steps - 1e-9)) / steps; }
export function fractionHorizontal(clientX: number, left: number, width: number): number { return width <= 0 ? 0 : clamp01((clientX - left) / width); }
