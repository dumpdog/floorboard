// Bridge to the iOS app shell (docs/NATIVE-BRIDGE.md). Without window.FloorboardNative (browser, Android app) nothing here
// does anything, except that the Android app is told the theme.
import { store } from './store.svelte';
import { ui } from './ui.svelte';
import { navItems } from './nav';
import { securityLevel } from './security';
import { DEFAULT_IOS_NAV, IOS_NAV_KEY, Poster, activeFold, foldTracks as tracksFor, parseIosNav, parseLayoutInfo, resolveIosNav, tabsMessage, toolbarMessage, type Fold, type FoldTracks, type IosNavMode, type NativeLayout, type NativeMessage } from './native-core';

interface NativeWindow extends Window {
  FloorboardNative?: { platform?: string; bridge?: number; nav?: boolean; layout?: unknown };
  webkit?: { messageHandlers?: { floorboard?: { postMessage(m: unknown): void } } };
}

class Native {
  /** The iOS app shell is around the panel. */
  present = $state(false);
  /** The iOS app shell supports native bars (regardless of the user's per-device navigation choice). */
  supportsNav = $state(false);
  /** Per-device iOS navigation choice: 'native' (system bars) or 'panel' (Floorboard's own navigation). */
  iosNavMode = $state<IosNavMode>(DEFAULT_IOS_NAV);
  /** True when ?iosnav= is present in the URL for this page load. */
  iosNavForced = $state(false);
  /** The app draws the tab bar and toolbar: the panel draws no navigation. */
  get nav(): boolean { return this.supportsNav && this.iosNavMode === 'native'; }
  layout = $state<NativeLayout>({ fold: null });
  /** The fold that changes the layout (null: none, or the display is flat). */
  get fold(): Fold | null { return this.supportsNav ? activeFold(this.layout) : null; }
  get axis(): 'vertical' | 'horizontal' | null { return this.fold?.axis ?? null; }
  private reloadPage: () => void = () => {
    if (typeof window !== 'undefined' && typeof location !== 'undefined') location.reload();
  };

  init(win: NativeWindow = window as NativeWindow, reload?: () => void): void {
    if (reload) this.reloadPage = reload;
    const n = win.FloorboardNative;
    if (!n) return;
    this.present = true;
    this.supportsNav = n.nav === true;
    let param: string | null = null;
    let stored: string | null = null;
    try { param = new URLSearchParams(win.location?.search ?? '').get('iosnav'); } catch { /* ignore */ }
    try { stored = win.localStorage?.getItem(IOS_NAV_KEY) ?? null; } catch { /* storage may be blocked */ }
    this.iosNavForced = parseIosNav(param) !== null;
    this.iosNavMode = resolveIosNav(param, stored);
    this.layout = parseLayoutInfo(n.layout);
    this.apply();
    win.addEventListener('fb-native', (e) => this.onEvent((e as CustomEvent).detail));
  }

  /** Switches between native iOS bars and panel navigation, persists per device, and reloads so UIKit hides/restores its overlays cleanly. */
  setIosNavMode(mode: IosNavMode): void {
    if (mode === this.iosNavMode) return;
    try { localStorage.setItem(IOS_NAV_KEY, mode); } catch { /* ignore */ }
    this.iosNavMode = mode;
    this.apply();
    if (this.supportsNav) this.reloadPage();
  }

  /** CSS side of the state: `data-native`, `data-native-app`, `data-fold` and the fold rect in px (--fold-x/-y/-w/-h) on the root. */
  private apply(): void {
    ui.setNative(this.nav, this.axis);
    if (typeof document === 'undefined') return;
    const el = document.documentElement, f = this.fold;
    el.toggleAttribute('data-native', this.nav);
    el.toggleAttribute('data-native-app', this.present);
    if (f) el.dataset.fold = f.axis; else delete el.dataset.fold;
    for (const [k, v] of [['x', f?.x], ['y', f?.y], ['w', f?.w], ['h', f?.h]] as const) {
      if (v === undefined) el.style.removeProperty('--fold-' + k); else el.style.setProperty('--fold-' + k, v + 'px');
    }
  }

  onEvent(d: { type?: string; id?: string; layout?: unknown } | null | undefined): void {
    if (!d) return;
    if (d.type === 'layout') { this.layout = parseLayoutInfo(d.layout); this.apply(); }
    else if (d.type === 'select' && typeof d.id === 'string') this.select(d.id);
    else if (d.type === 'toolbar') this.toolbar(d.id);
  }

  /** A tab was tapped: close popups, go there; the page that is already open scrolls to the top. */
  select(id: string): void {
    const p = store.route.page, current = p === 'room' || p === 'floorplan' ? 'home' : p;
    ui.close();
    if (id === current) { scrollToTop(); return; }
    if (['home', 'devices', 'media', 'climate', 'security'].includes(id)) store.go({ page: id as 'home' });
  }
  toolbar(id: string | undefined): void {
    if (id === 'scenes') ui.open({ t: 'scenes' });
    else if (id === 'status') store.go({ page: store.route.page === 'status' ? 'home' : 'status' });
  }
}
export const native = new Native();

function scrollToTop(): void {
  if (typeof document === 'undefined') return;
  for (const el of document.querySelectorAll<HTMLElement>('.content, .fpane, .blist, .mp.stack')) el.scrollTo({ top: 0, behavior: ui.lowPower ? 'auto' : 'smooth' });
}

/** Sends tabs, toolbar, modal and theme to the app on start and whenever they change (deduplicated). Call once, after the stores are started. */
export function startNative(post?: (m: NativeMessage) => void): () => void {
  if (!native.present) return syncAndroidBars();
  const send = post ?? ((m: NativeMessage) => (window as NativeWindow).webkit?.messageHandlers?.floorboard?.postMessage(m));
  const poster = new Poster(send);
  return $effect.root(() => {
    $effect(() => { if (native.nav) poster.send(tabsMessage(navItems(store.data), store.route.page, securityLevel(store.data.alarms))); });
    $effect(() => { if (native.nav) poster.send(toolbarMessage(store.route.page, store.online)); });
    $effect(() => { poster.send({ type: 'modal', open: ui.popup !== null }); });
    $effect(() => { poster.send({ type: 'theme', dark: store.theme === 'dark' }); });
  });
}

/** The Android app only needs the theme, for its system bar icons (window.FloorboardAndroid, MainActivity.java). */
function syncAndroidBars(): () => void {
  const android = typeof window === 'undefined' ? undefined : (window as unknown as { FloorboardAndroid?: { setTheme(theme: string): void } }).FloorboardAndroid;
  if (!android) return () => {};
  return $effect.root(() => { $effect(() => { android.setTheme(store.theme === 'light' ? 'light' : 'dark'); }); });
}

// ---- fold alignment for boxes ----

export interface FoldBoxOptions { fold: Fold | null; on?: (t: FoldTracks | null) => void }

/** Layout position of an element relative to the page (offsets ignore transforms, so entry animations do not matter). */
function layoutRect(el: HTMLElement): { x: number; y: number; w: number; h: number } {
  let x = 0, y = 0, n: HTMLElement | null = el;
  while (n) { x += n.offsetLeft - (n === el ? 0 : n.scrollLeft); y += n.offsetTop - (n === el ? 0 : n.scrollTop); n = n.offsetParent as HTMLElement | null; }
  return { x, y, w: el.offsetWidth, h: el.offsetHeight };
}

/**
 * Svelte action: while a fold is active, sets --f1 (px of the box on the first page), --fg (under the fold) and --f2 (second page) on the element, so a grid
 * can put a page in each track. Re-measures when the box, the window or the fold changes. Without a fold the properties are removed.
 */
export function foldBox(node: HTMLElement, opts: FoldBoxOptions) {
  let o = opts, raf = 0;
  const measure = () => {
    raf = 0;
    if (!o.fold) { for (const k of ['--f1', '--fg', '--f2']) node.style.removeProperty(k); o.on?.(null); return; }
    const t = tracksFor(layoutRect(node), o.fold);
    node.style.setProperty('--f1', t.first + 'px'); node.style.setProperty('--fg', t.gap + 'px'); node.style.setProperty('--f2', t.second + 'px');
    o.on?.(t);
  };
  const schedule = () => { if (!raf) raf = requestAnimationFrame(measure); };
  const ro = new ResizeObserver(schedule);
  ro.observe(node); if (node.parentElement) ro.observe(node.parentElement);
  window.addEventListener('resize', schedule);
  measure();
  return {
    update(next: FoldBoxOptions) { o = next; measure(); },
    destroy() { ro.disconnect(); window.removeEventListener('resize', schedule); if (raf) cancelAnimationFrame(raf); },
  };
}
