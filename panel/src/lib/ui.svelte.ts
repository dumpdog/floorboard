import { formFactor, type FormFactor } from './formfactor';
import { HOME_VIEW_KEY, parseHomeViews, resolveHomeView, storeHomeView, type HomeView } from './homeview';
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
  | { t: 'weather' }
  | null;

/** UI state that is not part of the house model: the open popup and the low-power setting. */
class Ui {
  popup = $state<Popup>(null);
  lowPowerSetting = $state<LowPowerSetting>('auto');
  /** Layout class from the viewport size (lib/formfactor.ts); `?form=phone` forces one for testing. */
  form = $state<FormFactor>('tablet');
  private forced: FormFactor | null = null;
  private homeViews = $state<Partial<Record<FormFactor, HomeView>>>({});
  /** Rooms list or floor plan on Home: the stored choice for this form factor, else its default. */
  get homeView(): HomeView { return resolveHomeView(this.form, this.homeViews); }
  setHomeView(v: HomeView): void {
    let raw: string | null = null; try { raw = localStorage.getItem(HOME_VIEW_KEY); } catch { /* storage may be blocked */ }
    const next = storeHomeView(raw, this.form, v);
    this.homeViews = parseHomeViews(next);
    try { localStorage.setItem(HOME_VIEW_KEY, next); } catch { /* ignore */ }
  }
  setSize(w: number, h: number): void {
    this.form = this.forced ?? formFactor(w, h);
    if (typeof document !== 'undefined') document.documentElement.dataset.form = this.form;
  }
  /** Called when the popup closes (the router uses it to leave a #/room deep link). */
  onclose: (() => void) | null = null;

  get lowPower(): boolean { return resolveLowPower(this.lowPowerSetting, typeof matchMedia !== 'undefined' && matchMedia('(prefers-reduced-motion: reduce)').matches); }

  init(): void {
    try {
      const q = new URLSearchParams(location.search).get('lowpower');
      this.lowPowerSetting = parseSetting(q ?? localStorage.getItem('hp_lowpower'));
      const f = new URLSearchParams(location.search).get('form');
      if (f === 'phone' || f === 'phone-landscape' || f === 'foldable-open' || f === 'tablet') this.forced = f;
      this.homeViews = parseHomeViews(localStorage.getItem(HOME_VIEW_KEY));
    } catch { /* storage may be blocked */ }
    if (typeof window !== 'undefined') {
      const size = () => this.setSize(window.innerWidth, window.innerHeight);
      size(); window.addEventListener('resize', size); window.addEventListener('orientationchange', size);
    }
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
