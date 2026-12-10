// Bridge to the iOS app shell (docs/NATIVE-BRIDGE.md). Without window.FloorboardNative (browser, Android app) nothing here does anything.
import { store } from './store.svelte';
import { ui } from './ui.svelte';
import { navItems } from './nav';
import { securityLevel } from './security';
import { Poster, activeFold, foldTracks as tracksFor, parseLayoutInfo, tabsMessage, toolbarMessage, type Fold, type FoldTracks, type NativeLayout, type NativeMessage } from './native-core';

interface NativeWindow extends Window {
  FloorboardNative?: { platform?: string; bridge?: number; nav?: boolean; layout?: unknown };
  webkit?: { messageHandlers?: { floorboard?: { postMessage(m: unknown): void } } };
}

class Native {
  /** The iOS app shell is around the panel. */
  present = $state(false);
  /** The app draws the tab bar and toolbar: the panel draws no navigation. */
  nav = $state(false);
  layout = $state<NativeLayout>({ fold: null });
  /** The fold that changes the layout (null: none, or the display is flat). Only with `nav`. */
  get fold(): Fold | null { return this.nav ? activeFold(this.layout) : null; }
  get axis(): 'vertical' | 'horizontal' | null { return this.fold?.axis ?? null; }

  init(win: NativeWindow = window as NativeWindow): void {
    const n = win.FloorboardNative;
    if (!n) return;
    this.present = true;
    this.nav = n.nav === true;
    this.layout = parseLayoutInfo(n.layout);
    this.apply();
    win.addEventListener('fb-native', (e) => this.onEvent((e as CustomEvent).detail));
  }

  /** CSS side of the state: `data-native`, `data-fold` and the fold rect in px (--fold-x/-y/-w/-h) on the root. */
  private apply(): void {
    ui.setNative(this.nav, this.axis);
    if (typeof document === 'undefined') return;
    const el = document.documentElement, f = this.fold;
    el.toggleAttribute('data-native', this.nav);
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
  for (const el of document.querySelectorAll<HTMLElement>('.content, .blist, .mp.stack')) el.scrollTo({ top: 0, behavior: ui.lowPower ? 'auto' : 'smooth' });
}

/** Sends tabs, toolbar, modal and theme to the app on start and whenever they change (deduplicated). Call once, after the stores are started. */
export function startNative(post?: (m: NativeMessage) => void): () => void {
  if (!native.present) return () => {};
  const send = post ?? ((m: NativeMessage) => (window as NativeWindow).webkit?.messageHandlers?.floorboard?.postMessage(m));
  const poster = new Poster(send);
  return $effect.root(() => {
    $effect(() => { if (native.nav) poster.send(tabsMessage(navItems(store.data), store.route.page, securityLevel(store.data.alarms))); });
    $effect(() => { if (native.nav) poster.send(toolbarMessage(store.route.page, store.online)); });
    $effect(() => { poster.send({ type: 'modal', open: ui.popup !== null }); });
    $effect(() => { poster.send({ type: 'theme', dark: store.theme === 'dark' }); });
  });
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
