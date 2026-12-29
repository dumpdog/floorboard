// @vitest-environment happy-dom
import { flushSync, mount, unmount } from 'svelte';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import LightPill from './LightPill.svelte';
import LightPopup from './LightPopup.svelte';
import { store } from '../lib/store.svelte';
import { ui } from '../lib/ui.svelte';
import type { Light } from '../lib/protocol';
import type { Transport, TransportHandlers } from '../lib/transport';

class Fake implements Transport {
  label = 'fake'; sent: string[] = []; h!: TransportHandlers;
  start(h: TransportHandlers) { this.h = h; }
  send(j: string) { this.sent.push(j); }
  stop() {}
}
const t = new Fake();
vi.useFakeTimers();
store.start(t);
const light = (p: Partial<Light> = {}): Light => ({ id: 7, name: 'Test Lamp', roomId: 1, online: true, on: true, level: 0.5, dimmable: true,
  colorModes: ['ct', 'hs'], kelvin: 2700, kelvinMin: 2200, kelvinMax: 6000, hs: [28, 65], effect: '', effects: ['Rainbow', 'Candle'], ...p });
const cmds = () => t.sent.map((s) => JSON.parse(s)).filter((c) => String(c.cmd).startsWith('light.'));
const lastCmd = () => cmds()[cmds().length - 1];
let app: Record<string, unknown> | null = null;
function show(l: Light) { store.data.lights = [l]; app = mount(LightPopup, { target: document.body, props: { id: l.id } }); flushSync(); }
const button = (text: string) => [...document.querySelectorAll('button')].find((b) => b.textContent!.trim() === text) as HTMLButtonElement;
const click = (text: string) => { button(text).click(); flushSync(); };
beforeEach(() => { t.h.onOnline(true); vi.advanceTimersByTime(1000); t.sent = []; });
afterEach(() => { if (app) void unmount(app); app = null; document.body.innerHTML = ''; ui.popup = null; });

describe('light popup', () => {
  it('has no colour controls for a plain dimmer', () => { show(light({ colorModes: [], effects: [] })); expect(document.querySelector('[data-testid="light-color"]')).toBeNull(); });
  it('sets white, colour and effect', () => {
    show(light());
    expect(document.querySelector('[data-testid="kelvin"]')!.textContent).toBe('2700 K'); expect(button('Cool')).toBeUndefined();
    click('Neutral'); expect(cmds()).toEqual([{ cmd: 'light.color', id: 7, kelvin: 4000 }]);
    expect(document.querySelector('[data-testid="kelvin"]')!.textContent).toBe('4000 K');
    click('Colour'); click('Red'); expect(lastCmd()).toEqual({ cmd: 'light.color', id: 7, hs: [0, 100] });
    expect(button('Red').getAttribute('aria-pressed')).toBe('true'); expect(store.data.lights[0].kelvin).toBeNull();
    click('Effects'); click('Candle'); expect(lastCmd()).toEqual({ cmd: 'light.color', id: 7, effect: 'Candle' }); expect(cmds()).toHaveLength(3);
  });
  it('never switches on a light that is off', () => {
    show(light({ on: false, level: 0, kelvin: null, hs: null }));
    expect(document.body.textContent).toContain('Turn on to adjust colour');
    expect(button('Warm').disabled).toBe(true); click('Colour'); expect(button('Red').disabled).toBe(true); click('Effects'); expect(button('Rainbow').disabled).toBe(true);
    store.setLightKelvin(7, 3000, true); store.setLightHs(7, [1, 2], true); store.setLightEffect(7, 'Rainbow');
    expect(cmds()).toEqual([]);
  });
});

describe('light colour commands', () => {
  it('are rate limited and always end with the last value', () => {
    store.data.lights = [light()];
    for (const k of [3000, 3100, 3200, 3300]) store.setLightKelvin(7, k);
    expect(cmds().map((c) => c.kelvin)).toEqual([3000]);
    vi.advanceTimersByTime(200); expect(cmds().map((c) => c.kelvin)).toEqual([3000, 3300]);
    store.setLightKelvin(7, 3400); store.setLightHs(7, [10, 90], true);   // the newer colour replaces the waiting white
    expect(lastCmd()).toEqual({ cmd: 'light.color', id: 7, hs: [10, 90] }); vi.advanceTimersByTime(500); expect(cmds()).toHaveLength(3);
  });
});

describe('light card', () => {
  it('opens the popup from the palette button', () => {
    app = mount(LightPill, { target: document.body, props: { l: light() } }); flushSync();
    (document.querySelector('[aria-label="Test Lamp colour"]') as HTMLButtonElement).click();
    expect(ui.popup).toEqual({ t: 'light', id: 7 });
  });
  it('has no palette button without colour', () => {
    app = mount(LightPill, { target: document.body, props: { l: light({ colorModes: [], effects: [] }) } }); flushSync();
    expect(document.querySelector('.pal')).toBeNull();
  });
});
