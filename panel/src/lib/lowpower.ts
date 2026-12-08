/** Low-power mode: no backdrop blur, no animation. Automatic when the browser asks for reduced motion, or set by hand on the Status page. */
export type LowPowerSetting = 'auto' | 'on' | 'off';

export function resolveLowPower(setting: LowPowerSetting, prefersReducedMotion: boolean): boolean {
  return setting === 'on' ? true : setting === 'off' ? false : prefersReducedMotion;
}

export function parseSetting(v: string | null | undefined): LowPowerSetting { return v === 'on' || v === 'off' ? v : 'auto'; }
