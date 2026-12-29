// @vitest-environment happy-dom
import { flushSync, mount, tick, unmount } from 'svelte';
import { afterEach, beforeAll, beforeEach, describe, expect, it } from 'vitest';
import CoverPopup from './CoverPopup.svelte';
import { store } from '../lib/store.svelte';
import type { Cover } from '../lib/protocol';
import type { Transport, TransportHandlers } from '../lib/transport';

class Fake implements Transport {
  label = 'fake'; sent: string[] = []; h!: TransportHandlers;
  start(h: TransportHandlers) { this.h = h; }
  send(j: string) { this.sent.push(j); }
  stop() {}
}
const t = new Fake();
const cover = (p: Partial<Cover> = {}): Cover => ({ id: 1, name: 'Test Shade', roomId: 1, online: true, deviceClass: 'shade', state: 'open', position: 50, tilt: null,
  canOpen: true, canClose: true, canStop: true, canPosition: true, canTilt: false, guarded: false, canOpenAccess: false, needsPin: false, ...p });
const garage = (p: Partial<Cover> = {}) => cover({ name: 'Test Garage', deviceClass: 'garage', guarded: true, canOpenAccess: true, canPosition: false, state: 'closed', position: 0, ...p });
const cmds = () => t.sent.map((s) => JSON.parse(s)).filter((c) => String(c.cmd).startsWith('cover.'));
let app: Record<string, unknown> | null = null;
function show(c: Cover) { store.data.covers = [c]; app = mount(CoverPopup, { target: document.body, props: { id: c.id } }); flushSync(); }
const button = (text: string) => [...document.querySelectorAll('button')].find((b) => b.textContent!.trim() === text) as HTMLButtonElement;
const click = (text: string) => { button(text).click(); flushSync(); };

describe('cover popup', () => {
  beforeAll(() => { store.start(t); });
  beforeEach(() => { store.online = true; t.sent = []; });
  afterEach(() => { if (app) void unmount(app); app = null; document.body.innerHTML = ''; });

  it('moves an ordinary shade with one tap', () => {
    show(cover()); click('Open'); click('Stop'); click('Close');
    expect(cmds()).toEqual([{ cmd: 'cover.open', id: 1 }, { cmd: 'cover.stop', id: 1 }, { cmd: 'cover.close', id: 1 }]);
  });
  it('sends the position on release only, and nothing for a cancelled touch', () => {
    show(cover());
    const el = document.querySelector('[data-testid="shade-slider"]') as HTMLElement;
    el.getBoundingClientRect = () => ({ top: 0, height: 200, left: 0, width: 100, right: 100, bottom: 200, x: 0, y: 0, toJSON() {} }) as DOMRect;
    el.setPointerCapture = () => {}; el.hasPointerCapture = () => true;
    const ev = (type: string, clientY: number) => { const e = new Event(type, { bubbles: true }); Object.assign(e, { pointerId: 1, clientY }); el.dispatchEvent(e); flushSync(); };
    ev('pointerdown', 100); ev('pointermove', 120); ev('pointermove', 150); expect(cmds()).toEqual([]);
    expect(el.getAttribute('aria-valuenow')).toBe('25');
    ev('pointerup', 160); expect(cmds()).toEqual([{ cmd: 'cover.position', id: 1, position: 20 }]);
    ev('pointerdown', 20); ev('pointercancel', 20); expect(cmds()).toHaveLength(1);
  });
  it('asks before a garage door opens or closes; stop is one tap', () => {
    show(garage()); click('Open'); expect(cmds()).toEqual([]);
    click('Cancel'); expect(button('Confirm open')).toBeUndefined();
    click('Close'); expect(cmds()).toEqual([]); click('Confirm close');
    click('Stop'); expect(cmds()).toMatchObject([{ cmd: 'cover.close', id: 1, confirm: true }, { cmd: 'cover.stop', id: 1 }]);
  });
  it('disables Open with a reason when the host does not allow it', () => {
    show(garage({ canOpenAccess: false }));
    expect(button('Open').disabled).toBe(true); expect(button('Close').disabled).toBe(false); expect(button('Stop').disabled).toBe(false);
    expect(document.body.textContent).toContain('Opening disabled in Admin');
  });
  it('wants the PIN to open, sends it once and shows a refusal', async () => {
    show(garage({ needsPin: true })); click('Open');
    expect(button('Confirm open').disabled).toBe(true);
    const input = document.querySelector('input') as HTMLInputElement;
    input.value = '0000'; input.dispatchEvent(new Event('input', { bubbles: true })); flushSync();
    click('Confirm open');
    const [c] = cmds(); expect(c).toMatchObject({ cmd: 'cover.open', id: 1, confirm: true, pin: '0000' });
    expect(input.value).toBe('');
    store['coverReq'].onError('wrong PIN', c.reqId); await tick(); await tick(); flushSync();
    expect(document.querySelector('[role="alert"]')!.textContent).toBe('wrong PIN');
    expect(cmds()).toHaveLength(1);
  });
  it('needs no PIN to close', () => { show(garage({ needsPin: true, state: 'open', position: 100 })); click('Close'); expect(document.querySelector('input')).toBeNull(); });
  it('asks before a guarded slider move', () => {
    show(garage({ canPosition: true, state: 'open', position: 50 }));
    const el = document.querySelector('[data-testid="shade-slider"]') as HTMLElement;
    el.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowUp', bubbles: true })); el.dispatchEvent(new KeyboardEvent('keyup', { key: 'ArrowUp', bubbles: true })); flushSync();
    expect(cmds()).toEqual([]); click('Confirm open');
    expect(cmds()).toMatchObject([{ cmd: 'cover.position', id: 1, position: 55, confirm: true }]);
  });
});
