import { formFactor, usesBottomNav, type FormFactor } from './formfactor';
import { HOME_VIEW_KEY, parseHomeViews, resolveHomeView, storeHomeView, type HomeView } from './homeview';
import { DEFAULT_TABLET, TABLET_KEY, parseLayout, parseTabletPrefs, resolveLayout, type SidePanelMode, type TabletLayout, type TabletPrefs } from './layout';
import { isIosBrowser } from './platform';
import { parseSetting, resolveLowPower, type LowPowerSetting } from './lowpower';
import { STYLE_KEY, parseHomeMode, parseStyle, resolveStyle, type HomeMode, type StyleTheme } from './style';

/** Temperature on the floor plan: hidden, under the room's name, or on the thermostat markers. */
export type FloorplanTempMode = 'off' | 'room' | 'icons';
export const FP_TEMP_KEY = 'fb_fp_temp';
export const parseFpTemp = (v: string | null | undefined): FloorplanTempMode => (v === 'off' || v === 'icons' ? v : 'room');

export type Popup =
  | { t: 'room'; roomId: number }
  | { t: 'light'; id: number }
  | { t: 'thermostat'; id: number }
  | { t: 'fan'; id: number; lightId?: number | null }
  | { t: 'lock'; id: number }
  | { t: 'cover'; id: number }
  | { t: 'media'; id: number }
  | { t: 'scenes' }
  | { t: 'albums'; player: string }
  | { t: 'zones'; player: string }
  | { t: 'sound'; player: string }
  | { t: 'keypad'; alarmId: number; action: 'arm' | 'disarm'; mode?: string }
  | { t: 'camera'; id: number }
  | { t: 'weather' }
  | { t: 'favourites' }
  | null;

/** UI state that is not part of the house model: the open popup and the low-power setting. */
class Ui {
  popup = $state<Popup>(null);
  /** Per device (`fb_fp_temp`). */
  fpTemp = $state<FloorplanTempMode>('room');
  setFpTemp(m: FloorplanTempMode): void {
    this.fpTemp = m;
    try { localStorage.setItem(FP_TEMP_KEY, m); } catch { /* ignore */ }
  }
  lowPowerSetting = $state<LowPowerSetting>('auto');
  /** Layout class from the viewport size (lib/formfactor.ts); `?form=phone` forces one for testing. */
  form = $state<FormFactor>('tablet');
  private forced: FormFactor | null = null;
  private homeViews = $state<Partial<Record<FormFactor, HomeView>>>({});
  /** Host-wide default home view mode (from `panelDefaults.homeMode`, STATE-BUS v1.13). */
  serverHomeMode = $state<HomeMode | null>(null);
  /** Rooms list or floor plan on Home: the stored choice for this form factor, else the server/form default. */
  get homeView(): HomeView { return resolveHomeView(this.form, this.homeViews, this.serverHomeMode); }
  setServerHomeMode(m: string | null | undefined): void {
    this.serverHomeMode = parseHomeMode(m);
  }
  setHomeView(v: HomeView): void {
    let raw: string | null = null; try { raw = localStorage.getItem(HOME_VIEW_KEY); } catch { /* storage may be blocked */ }
    const next = storeHomeView(raw, this.form, v);
    this.homeViews = parseHomeViews(next);
    try { localStorage.setItem(HOME_VIEW_KEY, next); } catch { /* ignore */ }
  }
  setSize(w: number, h: number): void {
    this.form = this.forced ?? formFactor(w, h);
    if (typeof document !== 'undefined') { document.documentElement.dataset.form = this.form; document.documentElement.dataset.layout = this.layout; }
  }

  /** Visual style theme: `?style=` > local override (`fb_style`) > host `panelDefaults` > fallback. */
  private storedStyle = $state<StyleTheme | null>(null);
  serverStyle = $state<StyleTheme | null>(null);
  private styleParam = $state<string | null>(null);
  get effectiveStyle(): StyleTheme { return resolveStyle(this.styleParam, this.storedStyle, this.serverStyle); }
  get style(): StyleTheme { return this.effectiveStyle; }
  get studio(): boolean { return this.effectiveStyle === 'studio'; }
  get hasStyleOverride(): boolean { return this.storedStyle !== null; }
  get styleForced(): boolean { return parseStyle(this.styleParam) !== null; }
  /** Tablet/desktop browser in Studio uses the full Studio shell; phones and native iOS keep their own navigation. */
  get studioShell(): boolean { return this.studio && !this.nativeNav && !usesBottomNav(this.form); }
  /** True when tapping a room on the floor plan updates controls inline instead of opening a modal popup. */
  get inlineRoom(): boolean { return this.barLayout || this.studioShell; }

  /** Stored tablet choices of this device (`fb_tablet`) and the `?layout=` override of this page load. */
  tablet = $state<TabletPrefs>({ ...DEFAULT_TABLET });
  private layoutParam: string | null = null;
  /** Where the navigation sits: only the tablet form factor has a choice, every other one reports 'sidebar' (not applicable). */
  get layout(): TabletLayout { return resolveLayout(this.form, this.layoutParam, this.tablet.layout, this.nativeNav); }
  /** True for the top bar and bottom bar layouts: navigation in a bar, room controls in side panels. In the app (native bars) the tablet form and every active fold work this way. */
  get barLayout(): boolean { return this.layout !== 'sidebar' || (this.nativeNav && this.foldAxis !== null); }
  /** The iOS app draws the navigation (lib/native.svelte.ts), and the axis of its active fold, if any. */
  nativeNav = $state(false);
  foldAxis = $state<'vertical' | 'horizontal' | null>(null);
  setNative(nav: boolean, axis: 'vertical' | 'horizontal' | null): void {
    this.nativeNav = nav; this.foldAxis = axis;
    if (typeof document !== 'undefined') document.documentElement.dataset.layout = this.layout;
  }
  get layoutForced(): boolean { return this.form === 'tablet' && parseLayout(this.layoutParam) !== null; }
  setTablet(patch: Partial<{ layout: TabletLayout; sidePanel: SidePanelMode }>): void {
    this.tablet = { ...this.tablet, ...patch };
    try { localStorage.setItem(TABLET_KEY, JSON.stringify(this.tablet)); } catch { /* ignore */ }
    if (typeof document !== 'undefined') document.documentElement.dataset.layout = this.layout;
  }
  /** Room chosen on the plan in the bar layouts: its controls show in the side panels instead of a popup. */
  selectedRoom = $state<number | null>(null);
  /** The side panels are folded away (session only). */
  panelCollapsed = $state(false);
  selectRoom(id: number | null): void { this.selectedRoom = id; if (id !== null) this.panelCollapsed = false; }
  /** What a tap on a room does: select it (bar layouts or Studio shell, on the plan) or open the popup. */
  openRoom(roomId: number): void { if (this.inlineRoom) this.selectRoom(this.selectedRoom === roomId ? null : roomId); else this.open({ t: 'room', roomId }); }
  /** Called when the popup closes (the router uses it to leave a #/room deep link). */
  onclose: (() => void) | null = null;

  get lowPower(): boolean { return resolveLowPower(this.lowPowerSetting, typeof matchMedia !== 'undefined' && matchMedia('(prefers-reduced-motion: reduce)').matches); }

  init(): void {
    try {
      const params = new URLSearchParams(location.search);
      this.layoutParam = params.get('layout');
      this.styleParam = params.get('style');
      const f = params.get('form');
      if (f === 'phone' || f === 'phone-landscape' || f === 'foldable-open' || f === 'tablet') this.forced = f;
      const q = params.get('lowpower');
      let storedLp: string | null = null, storedStyle: string | null = null, storedHv: string | null = null, storedTab: string | null = null;
      try {
        storedLp = localStorage.getItem('hp_lowpower');
        storedStyle = localStorage.getItem(STYLE_KEY);
        storedHv = localStorage.getItem(HOME_VIEW_KEY);
        storedTab = localStorage.getItem(TABLET_KEY);
      } catch { /* storage may be blocked */ }
      try { this.fpTemp = parseFpTemp(localStorage.getItem(FP_TEMP_KEY)); } catch { /* storage may be blocked */ }
      this.lowPowerSetting = parseSetting(q ?? storedLp);
      this.storedStyle = parseStyle(storedStyle);
      this.homeViews = parseHomeViews(storedHv);
      this.tablet = parseTabletPrefs(storedTab);
    } catch { /* ignore */ }
    if (typeof window !== 'undefined') {
      const size = () => this.setSize(window.innerWidth, window.innerHeight);
      size(); window.addEventListener('resize', size); window.addEventListener('orientationchange', size);
    }
    if (typeof navigator !== 'undefined' && typeof document !== 'undefined') {
      const nav = navigator as Navigator & { standalone?: boolean };
      document.documentElement.classList.toggle('ios', isIosBrowser(nav.userAgent, nav.maxTouchPoints ?? 0, !!nav.standalone || (typeof matchMedia !== 'undefined' && matchMedia('(display-mode: standalone)').matches)));
    }
    this.apply();
  }
  setStyle(s: StyleTheme): void {
    this.storedStyle = s;
    try { localStorage.setItem(STYLE_KEY, s); } catch { /* ignore */ }
    this.applyStyle();
  }
  setServerStyle(s: string | null | undefined): void {
    this.serverStyle = parseStyle(s);
    this.applyStyle();
  }
  clearStyleOverride(): void {
    this.storedStyle = null;
    try { localStorage.removeItem(STYLE_KEY); } catch { /* ignore */ }
    this.applyStyle();
  }
  private applyStyle(): void {
    if (typeof document !== 'undefined') document.documentElement.dataset.style = this.effectiveStyle;
  }
  setLowPower(s: LowPowerSetting): void {
    this.lowPowerSetting = s;
    try { localStorage.setItem('hp_lowpower', s); } catch { /* ignore */ }
    this.apply();
  }
  private apply(): void {
    if (typeof document !== 'undefined') {
      document.documentElement.classList.toggle('lowpower', this.lowPower);
      document.documentElement.dataset.style = this.effectiveStyle;
    }
  }

  open(p: Exclude<Popup, null>): void { this.popup = p; }
  close(): void { if (this.popup === null) return; this.popup = null; this.onclose?.(); }
}

export const ui = new Ui();
