import { describe, expect, it } from 'vitest';
import { colorTabs, COLOR_SWATCHES, defaultTab, fractionToKelvin, hasLightColor, hsToCss, kelvinRange, kelvinToCss, kelvinToFraction, lightTintCss, lightTintInkCss, sameHs, sameKelvin, whitePresets } from './light-color';

const rgb = (s: string) => s.match(/\d+/g)!.map(Number);

describe('kelvinToCss', () => {
  it('goes from amber over soft white to a bluish daylight', () => {
    const [r1, g1, b1] = rgb(kelvinToCss(2000)); expect(r1).toBe(255); expect(g1).toBeLessThan(180); expect(b1).toBeLessThan(100);
    const [r2, g2, b2] = rgb(kelvinToCss(4000)); expect(r2).toBe(255); expect(Math.min(g2, b2)).toBeGreaterThan(200); expect(b2).toBeLessThan(g2);
    const [r3, , b3] = rgb(kelvinToCss(6500)); expect(b3).toBe(255); expect(r3).toBeLessThan(b3);
  });
  it('gets steadily bluer and stays put outside its table', () => {
    let last = -1;
    for (let k = 1500; k <= 6500; k += 100) { const b = rgb(kelvinToCss(k))[2]; expect(b).toBeGreaterThanOrEqual(last); last = b; }
    expect(kelvinToCss(500)).toBe(kelvinToCss(1500)); expect(kelvinToCss(20000)).toBe(kelvinToCss(10000));
  });
});

describe('hsToCss', () => {
  it.each([[[0, 100], [255, 0, 0]], [[120, 100], [0, 255, 0]], [[240, 100], [0, 0, 255]], [[360, 100], [255, 0, 0]], [[60, 100], [255, 255, 0]], [[200, 0], [255, 255, 255]], [[0, 50], [255, 128, 128]]] as [[number, number], number[]][])('%j', (hs, want) => {
    expect(rgb(hsToCss(hs))).toEqual(want);
  });
});

describe('lightTintCss', () => {
  it('is null without a colour, when off and when offline', () => {
    expect(lightTintCss(undefined)).toBeNull(); expect(lightTintCss({ on: true, online: true })).toBeNull();
    expect(lightTintCss({ on: false, online: true, hs: [0, 100] })).toBeNull(); expect(lightTintCss({ on: true, online: false, kelvin: 2700 })).toBeNull();
    expect(lightTintInkCss({ on: true, online: true, hs: null, kelvin: null })).toBeNull();
  });
  it('prefers Kelvin over the HS value reported with it', () => {
    expect(lightTintCss({ on: true, online: true, hs: [240, 100] })).toBe(hsToCss([240, 100]));
    expect(lightTintCss({ on: true, online: true, hs: [28, 65], kelvin: 2700 })).toBe(kelvinToCss(2700));
  });
  it('is darker for pale colours on a light plan', () => {
    const white = { on: true, online: true, kelvin: 5500 };
    expect(Math.max(...rgb(lightTintInkCss(white)!))).toBeLessThan(150);
    expect(lightTintInkCss({ on: true, online: true, hs: [240, 100] })).toBe(hsToCss([240, 100]));
  });
});

describe('tabs, ranges and presets', () => {
  it('shows what the light supports', () => {
    expect(hasLightColor({})).toBe(false); expect(hasLightColor({ colorModes: [], effects: [] })).toBe(false);
    expect(hasLightColor({ colorModes: ['ct'] })).toBe(true); expect(hasLightColor({ effects: ['Rainbow'] })).toBe(true);
    expect(colorTabs({ colorModes: ['ct', 'hs'], effects: ['Rainbow'] })).toEqual(['white', 'colour', 'effects']);
    expect(colorTabs({ colorModes: ['hs'] })).toEqual(['colour']);
  });
  it('opens on the active mode', () => {
    const both = { colorModes: ['ct', 'hs'], effects: ['Rainbow'] };
    expect(defaultTab(both)).toBe('white'); expect(defaultTab({ ...both, hs: [1, 90] })).toBe('colour'); expect(defaultTab({ ...both, hs: [28, 65], kelvin: 2700 })).toBe('white');
    expect(defaultTab({ colorModes: ['ct'], hs: [1, 90] })).toBe('white'); expect(defaultTab({ effects: ['Rainbow'] })).toBe('effects');
  });
  it('maps the slider to Kelvin within the bounds', () => {
    expect(kelvinRange({})).toEqual([2000, 6500]); expect(kelvinRange({ kelvinMin: 5000, kelvinMax: 3000 })).toEqual([2000, 6500]);
    const r = kelvinRange({ kelvinMin: 2202, kelvinMax: 6493 });
    expect(fractionToKelvin(0, r)).toBe(2202); expect(fractionToKelvin(1, r)).toBe(6493); expect(fractionToKelvin(0.5, r)).toBe(4350);
    expect(kelvinToFraction(2202, r)).toBe(0); expect(kelvinToFraction(9000, r)).toBe(1);
  });
  it('offers only whites the light can make', () => {
    expect(whitePresets({}).map((p) => p.name)).toEqual(['Candle', 'Warm', 'Neutral', 'Daylight', 'Cool']);
    expect(whitePresets({ kelvinMin: 2700, kelvinMax: 5000 }).map((p) => p.kelvin)).toEqual([2700, 4000]);
  });
  it('recognises the active preset and swatch', () => {
    expect(sameKelvin(2702, 2700)).toBe(true); expect(sameKelvin(null, 2700)).toBe(false); expect(sameKelvin(3000, 2700)).toBe(false);
    expect(sameHs([359, 99], [0, 100])).toBe(true); expect(sameHs([20, 100], [0, 100])).toBe(false); expect(sameHs(null, [0, 100])).toBe(false);
    for (const a of COLOR_SWATCHES) expect(COLOR_SWATCHES.filter((b) => sameHs(a.hs, b.hs))).toEqual([a]);
  });
});
