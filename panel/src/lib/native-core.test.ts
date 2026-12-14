import { describe, expect, it } from 'vitest';
import { DEFAULT_IOS_NAV, IOS_NAV_KEY, Poster, activeFold, foldPages, foldTracks, intersects, pageTitle, parseFold, parseIosNav, parseLayoutInfo, popupPage, resolveIosNav, tabsMessage, toolbarMessage, type Fold, type NativeMessage } from './native-core';
import { navItems } from './nav';
import { resolveLayout } from './layout';

const book: Fold = { x: 455.5, y: 0, w: 40, h: 669, axis: 'vertical', active: true };
const laptop: Fold = { x: 0, y: 455.5, w: 669, h: 40, axis: 'horizontal', active: true };
const items = navItems({ thermostats: [{} as never] });

describe('tabs message', () => {
  it('uses the panel nav items and selects the page', () => {
    const m = tabsMessage(items, 'media', 'none');
    expect(m).toEqual({ type: 'tabs', selected: 'media', items: [
      { id: 'home', title: 'Home', icon: 'home' }, { id: 'devices', title: 'Devices', icon: 'grid' }, { id: 'media', title: 'Media', icon: 'media' },
      { id: 'climate', title: 'Climate', icon: 'thermo' }, { id: 'security', title: 'Security', icon: 'shield' }] });
  });
  it('room and floorplan routes select Home, status selects nothing', () => {
    expect((tabsMessage(items, 'room', 'none') as { selected: string | null }).selected).toBe('home');
    expect((tabsMessage(items, 'status', 'none') as { selected: string | null }).selected).toBeNull();
  });
  it('maps the alarm state to the Security badge only', () => {
    const badge = (lvl: 'armed' | 'triggered' | 'busy' | 'none') => (tabsMessage(items, 'home', lvl) as { items: { id: string; badge?: string }[] }).items.map((i) => i.badge ?? '-').join(',');
    expect(badge('armed')).toBe('-,-,-,-,armed');
    expect(badge('triggered')).toBe('-,-,-,-,triggered');
    expect(badge('busy')).toBe('-,-,-,-,changing');
    expect(badge('none')).toBe('-,-,-,-,-');
  });
  it('omits climate without a thermostat', () => { expect((tabsMessage(navItems({ thermostats: [] }), 'home', 'none') as { items: unknown[] }).items).toHaveLength(4); });
});

describe('app limits', () => {
  it('caps tabs at 6 and titles at 60, and never sends empty tabs', () => {
    const many = Array.from({ length: 9 }, (_, i) => ({ page: 'home', label: 'x'.repeat(80) + i, icon: 'plan' })) as never;
    const m = tabsMessage(many, 'home', 'none') as { items: { title: string }[] };
    expect(m.items).toHaveLength(6); expect(m.items[0].title).toHaveLength(60);
    const sent: NativeMessage[] = []; const p = new Poster((x) => sent.push(x));
    expect(p.send({ type: 'tabs', items: [], selected: null })).toBe(false); expect(sent).toHaveLength(0);
  });
});

describe('toolbar message', () => {
  it('has the two round buttons and the page title', () => {
    expect(toolbarMessage('climate', true)).toEqual({ type: 'toolbar', title: 'Climate', items: [{ id: 'scenes', title: 'Scenes', icon: 'scene' }, { id: 'status', title: 'Status', icon: 'status', on: false }] });
  });
  it('marks status on and an unreachable host with a badge', () => {
    const m = toolbarMessage('status', false) as { items: { id: string; on?: boolean; badge?: boolean }[] };
    expect(m.items[1]).toMatchObject({ id: 'status', on: true, badge: true });
    expect(pageTitle('room')).toBe('Home');
  });
});

describe('poster', () => {
  it('posts a message once until it changes, per type', () => {
    const sent: NativeMessage[] = [];
    const p = new Poster((m) => sent.push(m));
    expect(p.send({ type: 'modal', open: false })).toBe(true);
    expect(p.send({ type: 'modal', open: false })).toBe(false);
    expect(p.send({ type: 'theme', dark: true })).toBe(true);
    expect(p.send({ type: 'modal', open: true })).toBe(true);
    expect(p.send({ type: 'modal', open: false })).toBe(true);
    expect(sent).toHaveLength(4);
  });
});

describe('fold parsing', () => {
  it('only an active fold counts, an empty rect is not a signal', () => {
    expect(activeFold(parseLayoutInfo({ fold: { ...book, active: false } }))).toBeNull();
    expect(activeFold(parseLayoutInfo({ fold: { x: 0, y: 0, w: 0, h: 0, axis: 'vertical', active: true } }))).toMatchObject({ axis: 'vertical' });
    expect(activeFold(parseLayoutInfo({ fold: null }))).toBeNull();
    expect(parseFold({ x: 1 })).toBeNull();
    expect(parseFold({ ...book, axis: 'diagonal' })).toBeNull();
  });
});

describe('fold maths', () => {
  it('splits the viewport into two pages and the fold', () => {
    const p = foldPages({ w: 951, h: 669 }, book);
    expect(p.first).toEqual({ x: 0, y: 0, w: 455.5, h: 669 });
    expect(p.gap).toEqual({ x: 455.5, y: 0, w: 40, h: 669 });
    expect(p.second).toEqual({ x: 495.5, y: 0, w: 455.5, h: 669 });
    const h = foldPages({ w: 669, h: 951 }, laptop);
    expect(h.first.h).toBe(455.5); expect(h.second.y).toBe(495.5); expect(h.second.h).toBe(455.5);
  });
  it('gives track sizes for a box inside the viewport', () => {
    expect(foldTracks({ x: 12, y: 0, w: 927, h: 600 }, book)).toEqual({ first: 443.5, gap: 40, second: 443.5 });
    expect(foldTracks({ x: 0, y: 70, w: 669, h: 800 }, laptop)).toEqual({ first: 385.5, gap: 40, second: 374.5 });
  });
  it('clamps a box that does not reach the fold', () => {
    expect(foldTracks({ x: 0, y: 0, w: 300, h: 100 }, book)).toEqual({ first: 300, gap: 0, second: 0 });
    expect(foldTracks({ x: 600, y: 0, w: 300, h: 100 }, book)).toEqual({ first: 0, gap: 0, second: 300 });
  });
  it('puts popups on the second page', () => {
    expect(popupPage(book)).toEqual({ page: 'second', inset: 'left', offset: 495.5 });
    expect(popupPage(laptop)).toEqual({ page: 'second', inset: 'top', offset: 495.5 });
    expect(popupPage(null)).toBeNull();
  });
  it('detects intersections with the fold', () => {
    const fold = foldPages({ w: 951, h: 669 }, book).gap;
    expect(intersects({ x: 400, y: 10, w: 100, h: 44 }, fold)).toBe(true);
    expect(intersects({ x: 355.5, y: 10, w: 100, h: 44 }, fold)).toBe(false);   // touching the edge is fine
  });
});

describe('layout in the app', () => {
  it('forces the bar layout for tablets whatever was stored, and leaves other forms alone', () => {
    expect(resolveLayout('tablet', null, 'sidebar', true)).toBe('top');
    expect(resolveLayout('tablet', null, 'sidebar', false)).toBe('sidebar');
    expect(resolveLayout('phone', null, 'top', true)).toBe('sidebar');
  });
});

describe('ios nav preference', () => {
  it('uses expected storage key and default', () => {
    expect(IOS_NAV_KEY).toBe('fb_ios_nav');
    expect(DEFAULT_IOS_NAV).toBe('native');
  });

  it('parses native and panel case-insensitively with trimming, rejecting invalid values', () => {
    expect(parseIosNav('native')).toBe('native');
    expect(parseIosNav('panel')).toBe('panel');
    expect(parseIosNav('  PANEL  ')).toBe('panel');
    expect(parseIosNav('\tNative\n')).toBe('native');
    expect(parseIosNav('')).toBeNull();
    expect(parseIosNav('rail')).toBeNull();
    expect(parseIosNav('studio')).toBeNull();
    expect(parseIosNav(null)).toBeNull();
    expect(parseIosNav(undefined)).toBeNull();
    expect(parseIosNav(123)).toBeNull();
    expect(parseIosNav(true)).toBeNull();
  });

  it('resolves query param > stored > default and falls back cleanly on invalid values', () => {
    expect(resolveIosNav(null, null)).toBe('native');
    expect(resolveIosNav(undefined, undefined)).toBe('native');
    expect(resolveIosNav(null, 'panel')).toBe('panel');
    expect(resolveIosNav('native', 'panel')).toBe('native');
    expect(resolveIosNav('panel', 'native')).toBe('panel');
    expect(resolveIosNav('  PANEL ', 'native')).toBe('panel');
    expect(resolveIosNav('invalid', 'panel')).toBe('panel');
    expect(resolveIosNav('invalid', 'also-invalid')).toBe('native');
    expect(resolveIosNav('', '  panel ')).toBe('panel');
  });
});
