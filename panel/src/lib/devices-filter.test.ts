// @vitest-environment happy-dom
import { flushSync, mount, unmount } from 'svelte';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { DEVICES_FILTER_KEY, availableFilters, deviceSections, parseDeviceFilter, resolveDeviceFilter } from './devices-filter';
import { emptyModel, type ModelData } from './model';
import { parseHash } from './route';
import { store } from './store.svelte';
import Devices from '../screens/Devices.svelte';

function home(): ModelData {
  const m = emptyModel();
  m.loaded = true;
  m.rooms = [{ id: 10, name: 'Kitchen' }, { id: 11, name: 'Office' }];
  m.lights = [{ id: 1, name: 'Pendant', roomId: 10, level: 1, on: true, online: true }, { id: 2, name: 'Desk', roomId: 11, level: 0, on: false, online: true }];
  m.locks = [{ id: 3, name: 'Back Door', roomId: 10, online: true, state: 'locked', canUnlock: false, needsPin: false, codeFormat: '', battery: null, changedBy: null }];
  m.switches = [{ id: 4, name: 'Coffee Maker', roomId: 10, online: true, on: false, deviceClass: 'outlet' }];
  return m;
}

describe('available filters', () => {
  it('lists only what the home has, in a fixed order, with All first', () => {
    expect(availableFilters(home()).map((c) => [c.id, c.label, c.count])).toEqual([['all', 'All', 4], ['lights', 'Lights', 2], ['locks', 'Locks', 1], ['switches', 'Switches', 1]]);
  });
  it('has no All for a single category, and nothing for an empty home', () => {
    const m = home(); m.locks = []; m.switches = [];
    expect(availableFilters(m).map((c) => c.id)).toEqual(['lights']);
    expect(availableFilters(emptyModel())).toEqual([]);
  });
  it('does not count devices in a room the page cannot show', () => {
    const m = home(); m.locks[0].roomId = 99;
    expect(availableFilters(m).map((c) => c.id)).toEqual(['all', 'lights', 'switches']);
  });
});

describe('sections per room', () => {
  it('all shows every device of a room', () => {
    expect(deviceSections(home()).map((s) => [s.room.name, s.count])).toEqual([['Kitchen', 3], ['Office', 1]]);
  });
  it('a category keeps only its devices and drops the other rooms', () => {
    const s = deviceSections(home(), 'locks');
    expect(s.map((x) => [x.room.name, x.count, x.locks.length, x.lights.length])).toEqual([['Kitchen', 1, 1, 0]]);
  });
  it('shades, climate and actions map to covers, thermostats and scenes', () => {
    const m = home();
    m.scenes = [{ id: 5, name: 'Dinner', roomId: 11, type: 'scene', active: false }];
    expect(deviceSections(m, 'actions')[0].scenes.map((x) => x.id)).toEqual([5]);
    expect(deviceSections(m, 'shades')).toEqual([]); expect(deviceSections(m, 'climate')).toEqual([]);
  });
});

describe('which filter is selected', () => {
  const have = availableFilters(home());
  it('the address wins over the stored choice', () => {
    expect(resolveDeviceFilter('locks', 'lights', have)).toBe('locks');
    expect(resolveDeviceFilter('all', 'lights', have)).toBe('all');
    expect(resolveDeviceFilter(undefined, 'lights', have)).toBe('lights');
    expect(resolveDeviceFilter('junk', 'lights', have)).toBe('lights');
  });
  it('falls back to all for a category without devices, junk, or nothing', () => {
    expect(resolveDeviceFilter('fans', 'lights', have)).toBe('all');
    expect(resolveDeviceFilter(null, 'fans', have)).toBe('all');
    expect(resolveDeviceFilter(null, 'junk', have)).toBe('all');
    expect(resolveDeviceFilter(null, null, [])).toBe('all');
  });
  it('is read from #/devices?type=', () => {
    for (const t of ['all', 'lights', 'shades', 'climate', 'media', 'locks', 'fans', 'switches', 'actions'] as const) {
      expect(parseDeviceFilter(t)).toBe(t); expect(parseHash('#/devices?type=' + t)).toEqual({ page: 'devices', type: t });
    }
    expect(parseHash('#/devices?type=doors')).toEqual({ page: 'devices' });
    expect(parseHash('#/media?type=locks')).toEqual({ page: 'media' });
  });
});

describe('Devices page', () => {
  let app: Record<string, unknown> | null = null;
  const chips = () => [...document.querySelectorAll<HTMLButtonElement>('[data-filter]')];
  const selected = () => chips().filter((c) => c.getAttribute('aria-pressed') === 'true').map((c) => c.dataset.filter);
  function show(hash: string, m = home()) { location.hash = hash; store.route = parseHash(hash); store.data = m; app = mount(Devices, { target: document.body }); flushSync(); }
  beforeEach(() => localStorage.clear());
  afterEach(async () => { if (app) await unmount(app); app = null; });

  it('a tap filters, is remembered, and replaces the type in the address', () => {
    show('#/devices?type=locks');
    expect(selected()).toEqual(['locks']); expect(document.querySelectorAll('section').length).toBe(1);
    chips().find((c) => c.dataset.filter === 'lights')!.click(); flushSync();
    expect(selected()).toEqual(['lights']); expect(document.querySelectorAll('section').length).toBe(2);
    expect(localStorage.getItem(DEVICES_FILTER_KEY)).toBe('lights'); expect(location.hash).toBe('#/devices?type=lights');
  });
  it('without a type in the address the stored choice is used; a link does not overwrite it', () => {
    localStorage.setItem(DEVICES_FILTER_KEY, 'switches');
    show('#/devices'); expect(selected()).toEqual(['switches']);
    store.route = parseHash('#/devices?type=locks'); flushSync();
    expect(selected()).toEqual(['locks']); expect(localStorage.getItem(DEVICES_FILTER_KEY)).toBe('switches');
  });
  it('shows no filter bar for a single category', () => {
    const m = home(); m.locks = []; m.switches = [];
    show('#/devices?type=locks', m);
    expect(chips()).toEqual([]); expect(document.querySelectorAll('section').length).toBe(2);
  });
});
