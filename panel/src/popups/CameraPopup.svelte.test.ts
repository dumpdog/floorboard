// @vitest-environment happy-dom
import { flushSync, mount, unmount } from 'svelte';
import { afterEach, describe, expect, it, vi } from 'vitest';
import CameraPopup from './CameraPopup.svelte';
import SwitchTile from '../components/SwitchTile.svelte';
import { store } from '../lib/store.svelte';
import type { CameraDetection, SwitchEntity } from '../lib/protocol';

let app: Record<string, unknown> | null = null;
function show(detections: CameraDetection[] = [], online = true) {
  store.data.cameras = [{ id: 1, name: 'Test Cam', roomId: 1, online, state: 'idle', stream: true, snapshotUrl: '/s', streamUrl: '/m', detections }];
  app = mount(CameraPopup, { target: document.body, props: { id: 1 } }); flushSync();
}
const by = (label: string) => document.querySelector(`button[aria-label="${label}"]`) as HTMLButtonElement;
const view = () => document.querySelector('[data-testid="camera-view"]') as HTMLElement;
const press = (key: string) => { document.body.dispatchEvent(new KeyboardEvent('keydown', { key, bubbles: true })); flushSync(); };
afterEach(() => { if (app) void unmount(app); app = null; document.body.innerHTML = ''; });

describe('camera popup', () => {
  it('zooms with the buttons and resets', () => {
    show(); const img = document.querySelector('img')!;
    by('Zoom 3x').click(); flushSync(); expect(img.style.transform).toContain('scale(3)'); expect(by('Zoom 3x').getAttribute('aria-pressed')).toBe('true');
    by('Zoom 1x').click(); flushSync(); expect(img.style.transform).toContain('scale(1)');
  });
  it('fills the viewport without the Fullscreen API, or when it is refused; Escape leaves only full screen', async () => {
    for (const api of [undefined, vi.fn(() => Promise.reject(new Error('blocked')))]) {
      show(); Object.defineProperty(view(), 'requestFullscreen', { value: api, configurable: true });
      const outer = vi.fn(); window.addEventListener('keydown', outer);   // the popup host closes on Escape here
      by('Full screen').click(); await Promise.resolve(); flushSync(); expect(view().classList.contains('full')).toBe(true);
      press('Escape'); expect(view().classList.contains('full')).toBe(false); expect(outer).not.toHaveBeenCalled();
      press('Escape'); expect(outer).toHaveBeenCalledTimes(1);
      window.removeEventListener('keydown', outer); void unmount(app!); app = null; document.body.innerHTML = '';
    }
  });
  it('lists the detections in words', () => {
    show([{ type: 'person', on: true, changed: Date.now() }, { type: 'package', on: false, changed: Date.now() - 130000 }, { type: 'animal', on: false, changed: 0 }]);
    expect([...document.querySelectorAll('.det')].map((x) => x.textContent!.trim())).toEqual(['PersonActive', 'Package2m ago']);
  });
  it('an offline camera has no zoom', () => { show([], false); expect(by('Zoom 2x').disabled).toBe(true); expect(document.body.textContent).toContain('Camera offline'); });
});

describe('switch tile', () => {
  it('says its state and is disabled while offline', () => {
    const sw: SwitchEntity = { id: 3, name: 'Test Kettle', roomId: 1, online: true, on: true, deviceClass: '' };
    store.online = true; app = mount(SwitchTile, { target: document.body, props: { sw } }); flushSync();
    const b = document.querySelector('[role="switch"]') as HTMLButtonElement; expect(b.getAttribute('aria-checked')).toBe('true'); expect(b.disabled).toBe(false); expect(document.body.textContent).toContain('On');
    void unmount(app); app = mount(SwitchTile, { target: document.body, props: { sw: { ...sw, online: false } } }); flushSync();
    expect((document.querySelector('[role="switch"]') as HTMLButtonElement).disabled).toBe(true); expect(document.body.textContent).toContain('Offline');
  });
});
