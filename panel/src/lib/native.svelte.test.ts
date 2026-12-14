// @vitest-environment happy-dom
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { flushSync } from 'svelte';
import { IOS_NAV_KEY, type NativeMessage } from './native-core';
import { native, startNative } from './native.svelte';
import { ui } from './ui.svelte';

const book = { x: 455.5, y: 0, w: 40, h: 669, axis: 'vertical' as const, active: true };

function resetNative() {
  localStorage.clear();
  document.documentElement.removeAttribute('data-native');
  document.documentElement.removeAttribute('data-native-app');
  delete document.documentElement.dataset.fold;
  window.history.replaceState({}, '', '/');
  native.present = false;
  native.supportsNav = false;
  native.iosNavMode = 'native';
  native.iosNavForced = false;
  native.layout = { fold: null };
  ui.setNative(false, null);
}

function makeWin(opts: { nav?: boolean; search?: string; fold?: typeof book | null }) {
  return {
    FloorboardNative: { platform: 'ios', bridge: 1, nav: opts.nav ?? true, layout: { fold: opts.fold ?? null } },
    location: { search: opts.search ?? '' },
    localStorage,
    addEventListener: vi.fn(),
  } as unknown as Parameters<typeof native.init>[0];
}

describe('native iOS nav mode', () => {
  beforeEach(resetNative);

  it('defaults to native bars when FloorboardNative.nav is true', () => {
    const reload = vi.fn();
    native.init(makeWin({ nav: true }), reload);
    expect(native.present).toBe(true);
    expect(native.supportsNav).toBe(true);
    expect(native.iosNavMode).toBe('native');
    expect(native.iosNavForced).toBe(false);
    expect(native.nav).toBe(true);
    expect(document.documentElement.hasAttribute('data-native')).toBe(true);
    expect(reload).not.toHaveBeenCalled();
  });

  it('reads panel mode from localStorage, hides native bars, and keeps active fold', () => {
    localStorage.setItem(IOS_NAV_KEY, 'panel');
    native.init(makeWin({ nav: true, fold: book }), vi.fn());
    expect(native.supportsNav).toBe(true);
    expect(native.iosNavMode).toBe('panel');
    expect(native.iosNavForced).toBe(false);
    expect(native.nav).toBe(false);
    expect(native.fold).toEqual(book);
    expect(document.documentElement.hasAttribute('data-native')).toBe(false);
    expect(document.documentElement.hasAttribute('data-native-app')).toBe(true);
    expect(document.documentElement.dataset.fold).toBe('vertical');
  });

  it('lets ?iosnav= beat localStorage and sets iosNavForced', () => {
    localStorage.setItem(IOS_NAV_KEY, 'native');
    native.init(makeWin({ nav: true, search: '?iosnav=panel' }), vi.fn());
    expect(native.iosNavMode).toBe('panel');
    expect(native.iosNavForced).toBe(true);
    expect(native.nav).toBe(false);
  });

  it('setIosNavMode persists, toggles data-native, reloads once, and ignores no-op', () => {
    const reload = vi.fn();
    native.init(makeWin({ nav: true }), reload);

    native.setIosNavMode('native');
    expect(reload).not.toHaveBeenCalled();

    native.setIosNavMode('panel');
    expect(localStorage.getItem(IOS_NAV_KEY)).toBe('panel');
    expect(native.iosNavMode).toBe('panel');
    expect(native.nav).toBe(false);
    expect(document.documentElement.hasAttribute('data-native')).toBe(false);
    expect(document.documentElement.hasAttribute('data-native-app')).toBe(true);
    expect(reload).toHaveBeenCalledTimes(1);

    native.setIosNavMode('native');
    expect(localStorage.getItem(IOS_NAV_KEY)).toBe('native');
    expect(native.nav).toBe(true);
    expect(document.documentElement.hasAttribute('data-native')).toBe(true);
    expect(reload).toHaveBeenCalledTimes(2);
  });

  it('startNative omits tabs and toolbar in panel mode while keeping modal and theme', () => {
    localStorage.setItem(IOS_NAV_KEY, 'panel');
    native.init(makeWin({ nav: true }), vi.fn());
    const sent: NativeMessage[] = [];
    const stop = startNative((m) => sent.push(m));
    flushSync();
    expect(sent.map((m) => m.type).sort()).toEqual(['modal', 'theme']);
    stop();
  });
});
