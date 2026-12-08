import type { ModelData } from './model';

export type NavPage = 'home' | 'devices' | 'media' | 'climate' | 'security';
export interface NavItem { page: NavPage; label: string; icon: string }
export const MAX_BOTTOM_ITEMS = 5;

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

/** Items shown in the bottom bar and the ones that move into "More" (only when there are more than five). */
export function bottomItems(items: NavItem[]): { shown: NavItem[]; more: NavItem[] } {
  if (items.length <= MAX_BOTTOM_ITEMS) return { shown: items, more: [] };
  return { shown: items.slice(0, MAX_BOTTOM_ITEMS - 1), more: items.slice(MAX_BOTTOM_ITEMS - 1) };
}
