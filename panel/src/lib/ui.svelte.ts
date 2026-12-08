import { parseSetting, resolveLowPower, type LowPowerSetting } from './lowpower';

export type Popup =
  | { t: 'room'; roomId: number }
  | { t: 'light'; id: number }
  | { t: 'thermostat'; id: number }
  | { t: 'media'; id: number }
  | { t: 'scenes' }
  | { t: 'albums'; player: string }
  | { t: 'zones'; player: string }
  | { t: 'keypad'; alarmId: number; action: 'arm' | 'disarm'; mode?: string }
  | { t: 'camera'; id: number }
  | null;

/** UI state that is not part of the house model: the open popup and the low-power setting. */
class Ui {
  popup = $state<Popup>(null);
  lowPowerSetting = $state<LowPowerSetting>('auto');
  /** Called when the popup closes (the router uses it to leave a #/room deep link). */
  onclose: (() => void) | null = null;

  get lowPower(): boolean { return resolveLowPower(this.lowPowerSetting, typeof matchMedia !== 'undefined' && matchMedia('(prefers-reduced-motion: reduce)').matches); }

  init(): void {
    try {
      const q = new URLSearchParams(location.search).get('lowpower');
      this.lowPowerSetting = parseSetting(q ?? localStorage.getItem('hp_lowpower'));
    } catch { /* storage may be blocked */ }
    this.apply();
  }
  setLowPower(s: LowPowerSetting): void {
    this.lowPowerSetting = s;
    try { localStorage.setItem('hp_lowpower', s); } catch { /* ignore */ }
    this.apply();
  }
  private apply(): void { if (typeof document !== 'undefined') document.documentElement.classList.toggle('lowpower', this.lowPower); }

  open(p: Exclude<Popup, null>): void { this.popup = p; }
  close(): void { if (this.popup === null) return; this.popup = null; this.onclose?.(); }
}

export const ui = new Ui();
