import { ui } from './ui.svelte';

/** False in low-power mode or when the browser asks for reduced motion: no slide, bounce or fade animations. */
export function motionOk(): boolean {
  if (ui.lowPower) return false;
  return !(typeof matchMedia !== 'undefined' && matchMedia('(prefers-reduced-motion: reduce)').matches);
}

/** Floor change slide, in ms (0 = no animation). */
export const floorSlideMs = (): number => (motionOk() ? 250 : 0);
