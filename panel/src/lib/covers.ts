// Shades, blinds, garage doors and gates (STATE-BUS v1.19): icons, words and the rules the panel shares with the host. Pure functions, no DOM.
import type { Cover } from './protocol';

export function coverIcon(c: Pick<Cover, 'deviceClass'>): 'garage' | 'door' | 'shade' {
  return c.deviceClass === 'garage' || c.deviceClass === 'gate' ? 'garage' : c.deviceClass === 'door' ? 'door' : 'shade';
}

export function coverStateText(c: Pick<Cover, 'online' | 'state' | 'position'>): string {
  if (!c.online) return 'Offline';
  switch (c.state) {
    case 'opening': return 'Opening…';
    case 'closing': return 'Closing…';
    case 'closed': return 'Closed';
    case 'open': return c.position !== null && c.position > 0 && c.position < 100 ? 'Open ' + c.position + '%' : 'Open';
    case 'stopped': return 'Stopped';
    default: return 'Unknown';
  }
}

/** Garage doors, gates and doors: opening needs permission, confirmation and maybe a PIN; closing needs confirmation. */
export const isGuardedCover = (c: Pick<Cover, 'guarded'>): boolean => c.guarded;

/** Anything but fully closed (moving counts as open); false when offline or unknown. */
export const isCoverOpen = (c: Pick<Cover, 'online' | 'state'>): boolean => c.online && ['open', 'opening', 'closing', 'stopped'].includes(c.state);

/** How much of the opening is covered, 0 (open) to 1 (closed); null when the cover does not say. */
export function coverClosedness(c: Pick<Cover, 'online' | 'state' | 'position'>): number | null {
  if (!c.online) return null;
  if (c.position !== null) return 1 - Math.min(100, Math.max(0, c.position)) / 100;
  return c.state === 'closed' ? 1 : c.state === 'unknown' ? null : 0;
}

/** What moving to a position means for a guarded cover; the same rule as the host (Cover.IsOpeningTo): an unknown position counts as closed. */
export function coverMove(c: Pick<Cover, 'state' | 'position'>, position: number): 'opening' | 'closing' | 'none' {
  if (position > (c.position ?? 0) || (c.state === 'closed' && position > 0)) return 'opening';
  return position < (c.position ?? 100) ? 'closing' : 'none';
}
