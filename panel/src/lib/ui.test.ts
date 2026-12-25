// @vitest-environment happy-dom
import { describe, expect, it } from 'vitest';
import { FP_TEMP_KEY, parseFpTemp, ui } from './ui.svelte';
import { parseSetting, resolveLowPower } from './lowpower';
import { arcPath, dialRange, pointToValue, polar, splitTemp, valueToAngle } from './dial';
import { fractionHorizontal, fractionVertical, snapFraction } from './slider-math';
import { parseHash } from './route';

describe('low-power mode', () => {
  it('is automatic when the browser prefers reduced motion', () => {
    expect(resolveLowPower('auto', true)).toBe(true);
    expect(resolveLowPower('auto', false)).toBe(false);
  });
  it('the setting wins over the browser preference', () => {
    expect(resolveLowPower('on', false)).toBe(true);
    expect(resolveLowPower('off', true)).toBe(false);
  });
  it('parses stored values', () => { expect(parseSetting('on')).toBe('on'); expect(parseSetting('x')).toBe('auto'); expect(parseSetting(null)).toBe('auto'); });
});

describe('dial geometry', () => {
  const { min, max } = dialRange('F');
  it('maps values to angles on a 270 degree ring', () => {
    expect(valueToAngle(min, min, max)).toBe(135); expect(valueToAngle(max, min, max)).toBe(405); expect(valueToAngle(70, min, max)).toBe(270);
    expect(valueToAngle(5, min, max)).toBe(135);   // clamped
  });
  it('maps a touch back to a value and rounds to the step', () => {
    const c = { x: 100, y: 100 };
    const top = polar(c.x, c.y, 80, 270);   // straight up = middle of the ring
    expect(pointToValue(c.x, c.y, top.x, top.y, min, max, 1)).toBe(70);
    const start = polar(c.x, c.y, 80, 135);
    expect(pointToValue(c.x, c.y, start.x, start.y, min, max, 1)).toBe(min);
    const end = polar(c.x, c.y, 80, 405);
    expect(pointToValue(c.x, c.y, end.x, end.y, min, max, 1)).toBe(max);
    const t = polar(c.x, c.y, 80, valueToAngle(70.4, min, max));
    expect(pointToValue(c.x, c.y, t.x, t.y, min, max, 0.5)).toBe(70.5);
  });
  it('a touch in the gap snaps to the nearer end', () => {
    expect(pointToValue(100, 100, 60, 190, min, max, 1)).toBe(min);   // bottom-left of the gap
    expect(pointToValue(100, 100, 140, 190, min, max, 1)).toBe(max);  // bottom-right
  });
  it('builds an arc path', () => {
    expect(arcPath(100, 100, 50, 135, 405)).toMatch(/^M.* A50 50 0 1 1 /);
    expect(arcPath(100, 100, 50, 135, 200)).toMatch(/A50 50 0 0 1 /);
  });
  it('splits a temperature into whole and decimal', () => {
    expect(splitTemp(20.3)).toEqual({ whole: '20', frac: '3' }); expect(splitTemp(69)).toEqual({ whole: '69', frac: '' });
    expect(splitTemp(null)).toEqual({ whole: '--', frac: '' }); expect(splitTemp(68.54)).toEqual({ whole: '68', frac: '5' });
  });
});

describe('slider math and routes', () => {
  it('snaps to steps: each band is one step, the bottom edge is off', () => {
    expect([0, 0.05, 0.1, 1 / 3, 0.4, 2 / 3, 0.7, 1].map((v) => Math.round(snapFraction(v, 3) * 3))).toEqual([0, 0, 1, 1, 2, 2, 3, 3]);
    expect(snapFraction(0.42, 0)).toBe(0.42);
  });
  it('vertical: top is full', () => { expect(fractionVertical(0, 0, 200)).toBe(1); expect(fractionVertical(200, 0, 200)).toBe(0); expect(fractionVertical(50, 0, 200)).toBe(0.75); expect(fractionVertical(-30, 0, 200)).toBe(1); });
  it('horizontal clamps', () => { expect(fractionHorizontal(50, 0, 200)).toBe(0.25); expect(fractionHorizontal(500, 0, 200)).toBe(1); expect(fractionHorizontal(1, 0, 0)).toBe(0); });
  it('new pages parse, the old plan link is Home', () => {
    expect(parseHash('#/devices')).toEqual({ page: 'devices' }); expect(parseHash('#/climate')).toEqual({ page: 'climate' });
    expect(parseHash('#/floorplan')).toEqual({ page: 'home' });
  });
});

describe('floor plan temperature setting', () => {
  it('parses the stored value, showing it in the room name by default', () => {
    expect([null, 'x', 'off', 'room', 'icons'].map(parseFpTemp)).toEqual(['room', 'room', 'off', 'room', 'icons']);
  });
  it('is kept on this device and read back on start', () => {
    ui.setFpTemp('off');
    expect(localStorage.getItem(FP_TEMP_KEY)).toBe('off');
    localStorage.setItem(FP_TEMP_KEY, 'icons');
    ui.init();
    expect(ui.fpTemp).toBe('icons');
  });
});
