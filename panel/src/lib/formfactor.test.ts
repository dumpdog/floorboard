import { describe, expect, it } from 'vitest';
import { formFactor, usesBottomNav } from './formfactor';
import { defaultHomeView, parseHomeViews, resolveHomeView, storeHomeView } from './homeview';
import { navItems, scrollEdges, scrollTargetFor } from './nav';

describe('form factor', () => {
  it('detects phones in portrait and landscape', () => {
    expect(formFactor(390, 844)).toBe('phone');
    expect(formFactor(360, 800)).toBe('phone');
    expect(formFactor(599, 900)).toBe('phone');
    expect(formFactor(844, 390)).toBe('phone-landscape');
    expect(formFactor(932, 430)).toBe('phone-landscape');
  });
  it('detects an open foldable by near-square aspect', () => {
    expect(formFactor(720, 830)).toBe('foldable-open');
    expect(formFactor(830, 720)).toBe('foldable-open');
    expect(formFactor(884, 1104)).toBe('foldable-open');
    expect(formFactor(1104, 884)).toBe('foldable-open');
  });
  it('keeps tablets and wall panels as the tablet design', () => {
    expect(formFactor(1280, 800)).toBe('tablet');
    expect(formFactor(800, 1280)).toBe('tablet');
    expect(formFactor(1024, 768)).toBe('foldable-open');   // 4:3 below 900 on the short side counts as a fold, per the rule
    expect(formFactor(1280, 900)).toBe('tablet');
    expect(formFactor(1920, 1080)).toBe('tablet');
    expect(formFactor(900, 900)).toBe('tablet');
  });
  it('falls back to the tablet between the phone and fold rules', () => {
    expect(formFactor(800, 560)).toBe('tablet');   // short 560 landscape: not a phone-landscape (>= 500), not foldable (< 600)
    expect(formFactor(0, 0)).toBe('tablet');
  });
  it('uses the bottom bar everywhere but the tablet', () => {
    expect(usesBottomNav('phone')).toBe(true); expect(usesBottomNav('phone-landscape')).toBe(true); expect(usesBottomNav('foldable-open')).toBe(true); expect(usesBottomNav('tablet')).toBe(false);
  });
});

describe('home view', () => {
  it('defaults: rooms on phones, plan on foldables and tablets', () => {
    expect(defaultHomeView('phone')).toBe('rooms'); expect(defaultHomeView('phone-landscape')).toBe('rooms');
    expect(defaultHomeView('foldable-open')).toBe('plan'); expect(defaultHomeView('tablet')).toBe('plan');
  });
  it('remembers the choice per form factor', () => {
    let raw = storeHomeView(null, 'phone', 'plan');
    raw = storeHomeView(raw, 'foldable-open', 'rooms');
    const s = parseHomeViews(raw);
    expect(resolveHomeView('phone', s)).toBe('plan');
    expect(resolveHomeView('foldable-open', s)).toBe('rooms');
    expect(resolveHomeView('phone-landscape', s)).toBe('rooms');
  });
  it('the tablet always shows the plan and bad storage is ignored', () => {
    expect(resolveHomeView('tablet', { tablet: 'rooms' })).toBe('plan');
    expect(parseHomeViews('not json')).toEqual({});
    expect(parseHomeViews('{"phone":"sideways"}')).toEqual({});
  });
});

describe('bottom navigation items', () => {
  it('lists Climate only with a thermostat', () => {
    expect(navItems({ thermostats: [] }).map((i) => i.label)).toEqual(['Home', 'Devices', 'Media', 'Security']);
    expect(navItems({ thermostats: [{} as never] }).map((i) => i.label)).toEqual(['Home', 'Devices', 'Media', 'Climate', 'Security']);
  });
  it('scrolls the active item into view with a margin and never past the ends', () => {
    // 6 items of 72 px in a 360 px view: item 5 starts at 360
    expect(scrollTargetFor(0, 72, 360, 0, 432)).toBe(0);                 // already visible
    expect(scrollTargetFor(300, 72, 360, 0, 432)).toBe(36);              // right margin of 24 px, clamped to the end (72)
    expect(scrollTargetFor(360, 72, 360, 0, 560)).toBe(96);              // 360 + 72 + 24 - 360
    expect(scrollTargetFor(72, 72, 360, 200, 560)).toBe(48);             // scrolling back left leaves 24 px before the item
    expect(scrollTargetFor(500, 72, 360, 0, 560)).toBe(200);             // clamped to scrollWidth - viewWidth
    expect(scrollTargetFor(10, 72, 360, 100, 560)).toBe(0);              // never negative
  });
  it('reports which edges of the row still hide items', () => {
    expect(scrollEdges(0, 360, 360)).toEqual({ start: false, end: false });
    expect(scrollEdges(0, 360, 560)).toEqual({ start: false, end: true });
    expect(scrollEdges(100, 360, 560)).toEqual({ start: true, end: true });
    expect(scrollEdges(200, 360, 560)).toEqual({ start: true, end: false });
  });
});

describe('form factor: iPhone Duo and iPads', () => {
  it('an upright near-square inner display is foldable-open, landscape stays tablet', () => {
    expect(formFactor(669, 951)).toBe('foldable-open');
    expect(formFactor(951, 669)).toBe('tablet');
    expect(formFactor(951, 585)).toBe('tablet');
  });
  it('the outer display is a phone', () => {
    expect(formFactor(466, 678)).toBe('phone');
    expect(formFactor(678, 466)).toBe('phone-landscape');
  });
  it('iPads do not change', () => {
    for (const [w, h] of [[744, 1133], [820, 1180], [1024, 1366], [1366, 1024]] as const) expect(formFactor(w, h)).toBe('tablet');
  });
});
