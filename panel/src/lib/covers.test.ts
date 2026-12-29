import { describe, expect, it } from 'vitest';
import { coverClosedness, coverIcon, coverMove, coverStateText, isCoverOpen, isGuardedCover } from './covers';
import type { Cover } from './protocol';

const cover = (p: Partial<Cover> = {}): Cover => ({ id: 1, name: 'Test Shade', roomId: 1, online: true, deviceClass: 'shade', state: 'open', position: 75, tilt: null,
  canOpen: true, canClose: true, canStop: true, canPosition: true, canTilt: false, guarded: false, canOpenAccess: false, needsPin: false, ...p });

describe('covers', () => {
  it('picks an icon by device class', () => {
    expect(['garage', 'gate', 'door', 'shade', 'blind', 'curtain', ''].map((deviceClass) => coverIcon({ deviceClass }))).toEqual(['garage', 'garage', 'door', 'shade', 'shade', 'shade', 'shade']);
  });
  it('words the state', () => {
    const t = (p: Partial<Cover>) => coverStateText(cover(p));
    expect(t({ online: false })).toBe('Offline');
    expect(t({ state: 'opening' })).toBe('Opening…'); expect(t({ state: 'closing' })).toBe('Closing…');
    expect(t({ state: 'closed', position: 0 })).toBe('Closed'); expect(t({ state: 'stopped' })).toBe('Stopped');
    expect(t({})).toBe('Open 75%'); expect(t({ position: 100 })).toBe('Open'); expect(t({ position: null })).toBe('Open');
    expect(t({ state: 'unknown' })).toBe('Unknown');
  });
  it('knows guarded and open covers', () => {
    expect(isGuardedCover(cover())).toBe(false); expect(isGuardedCover(cover({ guarded: true }))).toBe(true);
    expect(isCoverOpen(cover())).toBe(true); expect(isCoverOpen(cover({ state: 'closing' }))).toBe(true);
    expect(isCoverOpen(cover({ state: 'closed' }))).toBe(false); expect(isCoverOpen(cover({ state: 'unknown' }))).toBe(false); expect(isCoverOpen(cover({ online: false }))).toBe(false);
  });
  it('measures how closed a cover is', () => {
    expect(coverClosedness(cover())).toBe(0.25); expect(coverClosedness(cover({ position: null }))).toBe(0);
    expect(coverClosedness(cover({ position: null, state: 'closed' }))).toBe(1); expect(coverClosedness(cover({ position: null, state: 'unknown' }))).toBeNull(); expect(coverClosedness(cover({ online: false }))).toBeNull();
  });
  it('tells opening from closing like the host does', () => {
    expect(coverMove(cover(), 80)).toBe('opening'); expect(coverMove(cover(), 10)).toBe('closing'); expect(coverMove(cover(), 75)).toBe('none');
    expect(coverMove(cover({ position: null, state: 'open' }), 1)).toBe('opening'); expect(coverMove(cover({ position: null }), 0)).toBe('closing');
    expect(coverMove(cover({ position: 5, state: 'closed' }), 3)).toBe('opening');
  });
});
