import type { ModelData } from './model';

export type NavPage = 'home' | 'devices' | 'media' | 'climate' | 'security';
export interface NavItem { page: NavPage; label: string; icon: string }

/** The pages of the main navigation. Climate only exists when the host reports a thermostat. */
export function navItems(m: Pick<ModelData, 'thermostats'>): NavItem[] {
  return [
    { page: 'home', label: 'Home', icon: 'plan' },
    { page: 'devices', label: 'Devices', icon: 'grid' },
    { page: 'media', label: 'Media', icon: 'media' },
    ...(m.thermostats.length > 0 ? [{ page: 'climate', label: 'Climate', icon: 'thermo' } as NavItem] : []),
    { page: 'security', label: 'Security', icon: 'shield' },
  ];
}

/**
 * Where to scroll a horizontal nav row so the active item is fully visible with a little room on both sides (`pad`).
 * Returns the current scrollLeft when the item is already visible; otherwise the nearest scrollLeft that shows it, clamped to the scrollable range.
 */
export function scrollTargetFor(itemLeft: number, itemWidth: number, viewWidth: number, scrollLeft: number, scrollWidth: number, pad = 24): number {
  const max = Math.max(0, scrollWidth - viewWidth);
  let t = scrollLeft;
  if (itemLeft - pad < scrollLeft) t = itemLeft - pad;
  else if (itemLeft + itemWidth + pad > scrollLeft + viewWidth) t = itemLeft + itemWidth + pad - viewWidth;
  return Math.min(max, Math.max(0, Math.round(t)));
}

/** Which edges of a horizontal scroller still hide content (drives the fade hints). */
export function scrollEdges(scrollLeft: number, viewWidth: number, scrollWidth: number): { start: boolean; end: boolean } {
  return { start: scrollLeft > 2, end: scrollLeft + viewWidth < scrollWidth - 2 };
}

/** True when a horizontal row's content is wider than its box, i.e. it has to scroll (sub-pixel rounding is ignored). */
export function rowOverflows(viewWidth: number, scrollWidth: number): boolean {
  return scrollWidth - viewWidth > 1;
}
