import { describe, expect, it } from 'vitest';
import { idlePanelContent, parseTabletPrefs, planSidePanels, resolveLayout } from './layout';
import { isIosBrowser } from './platform';
import { activePlayer } from './model';

describe('tablet layout choice', () => {
  it('defaults to the sidebar with an automatic side panel', () => {
    expect(parseTabletPrefs(null)).toEqual({ layout: 'sidebar', sidePanel: 'auto' });
    expect(parseTabletPrefs('not json')).toEqual({ layout: 'sidebar', sidePanel: 'auto' });
  });
  it('keeps valid stored values and repairs invalid ones field by field', () => {
    expect(parseTabletPrefs('{"layout":"top","sidePanel":"weather"}')).toEqual({ layout: 'top', sidePanel: 'weather' });
    expect(parseTabletPrefs('{"layout":"left","sidePanel":"both"}')).toEqual({ layout: 'sidebar', sidePanel: 'both' });
  });
  it('?layout= beats the stored choice, but only on the tablet form factor', () => {
    expect(resolveLayout('tablet', 'bottom', 'top')).toBe('bottom');
    expect(resolveLayout('tablet', null, 'top')).toBe('top');
    expect(resolveLayout('tablet', 'junk', 'top')).toBe('top');
    expect(resolveLayout('phone', 'bottom', 'top')).toBe('sidebar');
    expect(resolveLayout('foldable-open', 'top', 'top')).toBe('sidebar');
  });
});

describe('side panel content', () => {
  const have = (weather: boolean, playing: boolean, player = playing) => ({ weather, playing, player });
  it('auto shows media while playing, else weather, else nothing', () => {
    expect(idlePanelContent('auto', have(true, true))).toBe('media');
    expect(idlePanelContent('auto', have(true, false, true))).toBe('weather');
    expect(idlePanelContent('auto', have(false, false))).toBe('none');
    expect(idlePanelContent('auto', have(false, true))).toBe('media');
  });
  it('auto shows the home overview (media, last room) whenever there is a room to show', () => {
    expect(idlePanelContent('auto', { ...have(true, false, true), room: true })).toBe('home');
    expect(idlePanelContent('weather', { ...have(true, true), room: true })).toBe('weather');
  });
  it('weather and media only show what exists', () => {
    expect(idlePanelContent('weather', have(true, true))).toBe('weather');
    expect(idlePanelContent('weather', have(false, true))).toBe('none');
    expect(idlePanelContent('media', have(true, false, true))).toBe('media');
    expect(idlePanelContent('media', have(true, false, false))).toBe('none');
    expect(idlePanelContent('none', have(true, true))).toBe('none');
  });
  it('both degrades to whichever exists', () => {
    expect(idlePanelContent('both', have(true, false, true))).toBe('both');
    expect(idlePanelContent('both', have(true, false, false))).toBe('weather');
    expect(idlePanelContent('both', have(false, false, true))).toBe('media');
  });
});

describe('side panel placement', () => {
  const base = { width: 1366, roomSelected: false, roomHasLeft: true, roomHasRight: true, idle: 'weather' as const, collapsed: false };
  it('shows the idle content on the right when no room is selected', () => {
    expect(planSidePanels(base)).toEqual({ left: 'none', right: 'idle' });
    expect(planSidePanels({ ...base, idle: 'none' })).toEqual({ left: 'none', right: 'none' });
  });
  it('splits a selected room over both sides only when wide and both parts exist', () => {
    expect(planSidePanels({ ...base, roomSelected: true })).toEqual({ left: 'room-left', right: 'room-right' });
    expect(planSidePanels({ ...base, roomSelected: true, width: 1024 })).toEqual({ left: 'none', right: 'room' });
    expect(planSidePanels({ ...base, roomSelected: true, roomHasLeft: false })).toEqual({ left: 'none', right: 'room' });
  });
  it('a collapsed panel shows nothing', () => { expect(planSidePanels({ ...base, roomSelected: true, collapsed: true })).toEqual({ left: 'none', right: 'none' }); });
});

describe('iOS browser detection', () => {
  const iphone = 'Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Mobile/15E148 Safari/604.1';
  const ipadMac = 'Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Safari/605.1.15';
  it('recognises Safari on iPhone and on iPad (which reports a Mac)', () => {
    expect(isIosBrowser(iphone, 5, false)).toBe(true);
    expect(isIosBrowser(ipadMac, 5, false)).toBe(true);
  });
  it('not a real Mac, not an installed web app, not an app web view', () => {
    expect(isIosBrowser(ipadMac, 0, false)).toBe(false);
    expect(isIosBrowser(iphone, 5, true)).toBe(false);
    expect(isIosBrowser(iphone.replace(' Safari/604.1', ''), 5, false)).toBe(false);
    expect(isIosBrowser('Mozilla/5.0 (Linux; Android 14) Chrome/120 Mobile Safari/537.36', 5, false)).toBe(false);
  });
});

describe('active player', () => {
  const pl = (id: string, state: 'playing' | 'paused' | 'stopped', online = true) => ({ id, name: id, kind: 'x', online, state, title: '', artist: '', album: '', artUrl: null, durationMs: 0, positionMs: 0, positionAt: 0, shuffle: false, repeat: 'off' as const, canNext: false, canPrev: false, volume: null });
  it('prefers playing, then paused, then any online player', () => {
    expect(activePlayer([pl('a', 'stopped'), pl('b', 'paused'), pl('c', 'playing')])?.id).toBe('c');
    expect(activePlayer([pl('a', 'stopped'), pl('b', 'paused')])?.id).toBe('b');
    expect(activePlayer([pl('a', 'stopped', false), pl('b', 'stopped')])?.id).toBe('b');
    expect(activePlayer([pl('a', 'playing', false)])).toBeUndefined();
  });
});
