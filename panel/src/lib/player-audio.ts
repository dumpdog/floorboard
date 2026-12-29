import type { Player, PlayerAudioSetting } from './protocol';

/** Sound settings of a speaker (STATE-BUS v1.24): helpers for PlayerAudioSheet. */
export const hasSound = (p: Pick<Player, 'audio'> | undefined): boolean => (p?.audio?.length ?? 0) > 0;

type Range = Pick<PlayerAudioSetting, 'min' | 'max' | 'step'>;
const range = (s: Range) => { const min = s.min ?? 0, max = Math.max(min, s.max ?? 100); return { min, max, step: s.step && s.step > 0 ? s.step : 1 }; };

/** Position of a value on its slider, 0..1. */
export function toFraction(s: Range, value: number): number {
  const { min, max } = range(s);
  return max === min ? 0 : Math.min(1, Math.max(0, (value - min) / (max - min)));
}
/** The nearest step for a slider position, never outside min..max. */
export function fromFraction(s: Range, fraction: number): number {
  const { min, max, step } = range(s);
  const v = min + Math.round((fraction * (max - min)) / step) * step;
  return Math.min(max, Math.max(min, Number(v.toFixed(4))));   // no 0.30000000000000004
}
/** One arrow key press: at least one step of the setting, on long ranges a twentieth. */
export function keyStep(s: Range): number { const { min, max, step } = range(s); return max === min ? 1 : Math.min(1, Math.max(0.05, step / (max - min))); }

/** The badge next to a slider. Settings that go below zero show their sign. */
export function formatAudioValue(s: PlayerAudioSetting): string {
  const v = Number(s.value); if (!Number.isFinite(v)) return '--';
  const t = String(Number(v.toFixed(2)));
  return (s.min ?? 0) < 0 && v > 0 ? '+' + t : t.replace('-', '\u2212');
}
/** "very_high" -> "Very high" */
export const optionLabel = (o: string): string => { const t = o.replace(/_/g, ' ').trim(); return t.charAt(0).toUpperCase() + t.slice(1); };
