// @vitest-environment happy-dom
import { flushSync, mount, unmount } from 'svelte';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { HOUSE_ACTIONS, MAX_FAVOURITES, addFavourite, houseActionsFor, isFavourite, mediaRoomPlayerId, moveFavourite, parseFavourites, removeFavourite, resolveFavourites, sameFav, serialiseFavourites, toggleFavourite, type Favourite } from './favourites';
import { favourites } from './favourites.svelte';
import { emptyModel, type ModelData } from './model';
import type { Cover, Fan, Lock } from './protocol';
import { store } from './store.svelte';
import type { Transport, TransportHandlers } from './transport';
import { ui } from './ui.svelte';
import FavouritesEditor from '../components/FavouritesEditor.svelte';
import FavouritesRow from '../components/FavouritesRow.svelte';

describe('favourites', () => {
  const a = { k: 'scene', id: 1 } as const, b = { k: 'light', id: 2 } as const, c = { k: 'roomoff', id: 3 } as const;
  it('adds without duplicates, keeps order, caps the list', () => {
    expect(addFavourite(addFavourite([], a), b)).toEqual([a, b]);
    expect(addFavourite([a, b], a)).toEqual([a, b]);
    let l = [] as ReturnType<typeof parseFavourites>;
    for (let i = 0; i < MAX_FAVOURITES + 3; i++) l = addFavourite(l, { k: 'light', id: i });
    expect(l.length).toBe(MAX_FAVOURITES);
  });
  it('the same id of another kind is a different favourite', () => { expect(isFavourite([{ k: 'scene', id: 5 }], { k: 'light', id: 5 })).toBe(false); });
  it('removes and toggles', () => {
    expect(removeFavourite([a, b, c], b)).toEqual([a, c]);
    expect(toggleFavourite([a], b)).toEqual([a, b]);
    expect(toggleFavourite([a, b], a)).toEqual([b]);
  });
  it('moves one place and stops at the ends', () => {
    expect(moveFavourite([a, b, c], c, -1)).toEqual([a, c, b]);
    expect(moveFavourite([a, b, c], a, -1)).toEqual([a, b, c]);
    expect(moveFavourite([a, b, c], c, 1)).toEqual([a, b, c]);
    expect(moveFavourite([a, b, c], a, 1)).toEqual([b, a, c]);
  });
  it('round-trips through JSON and survives junk', () => {
    expect(parseFavourites(serialiseFavourites([a, b, c]))).toEqual([a, b, c]);
    expect(parseFavourites(null)).toEqual([]);
    expect(parseFavourites('{"k":"scene"}')).toEqual([]);
    expect(parseFavourites('[{"k":"scene","id":1},{"k":"bogus","id":2},{"k":"light"},{"k":"scene","id":1},null,{"k":"media","id":4,"x":1}]')).toEqual([a, { k: 'media', id: 4 }]);
  });
  it('resolves labels and state from the model and skips what is gone', () => {
    const m = emptyModel();
    m.rooms = [{ id: 10, name: 'Kitchen' }];
    m.scenes = [{ id: 1, name: 'Movie', roomId: 10, type: 'scene', active: true }];
    m.lights = [{ id: 2, name: 'Pendant', roomId: 10, level: 0.5, on: true, online: true }];
    m.media = [{ id: 4, roomId: 10, name: 'Kitchen Speaker', power: 'on', sourceId: 1, volume: 0.3, muted: false, volumeControl: 'discrete', sources: [{ id: 1, name: 'Plex', playerId: 'p1' }] }];
    m.players = [{ id: 'p1', name: 'P', kind: 'x', online: true, state: 'paused', title: 't', artist: '', album: '', artUrl: null, durationMs: 0, positionMs: 0, positionAt: 0, shuffle: false, repeat: 'off', canNext: false, canPrev: false, volume: null }];
    const r = resolveFavourites([a, b, { k: 'roomoff', id: 10 }, { k: 'media', id: 4 }, { k: 'scene', id: 99 }], m);
    expect(r.map((x) => [x.label, x.icon, x.active])).toEqual([['Movie', 'scene', true], ['Pendant', 'bulb', true], ['Kitchen off', 'power', false], ['Kitchen Speaker', 'speaker', false]]);
    expect(mediaRoomPlayerId(m, 4)).toBe('p1');
    expect(mediaRoomPlayerId(m, 77)).toBe('');
  });
});

const fan = (p: Partial<Fan> = {}): Fan => ({ id: 20, name: 'Ceiling Fan', roomId: 10, on: true, percentage: 67, percentageStep: 100 / 3, canSpeed: true, presetMode: '', presetModes: [], oscillating: null, direction: null, lightId: null, online: true, ...p });
const cover = (p: Partial<Cover> = {}): Cover => ({ id: 21, name: 'Shade', roomId: 10, online: true, deviceClass: 'shade', state: 'open', position: 50, tilt: null, canOpen: true, canClose: true, canStop: true, canPosition: true, canTilt: false, guarded: false, canOpenAccess: false, needsPin: false, ...p });
const garage = cover({ id: 22, name: 'Garage', deviceClass: 'garage', guarded: true, canOpenAccess: true, state: 'closed', position: 0 });
const lock = (p: Partial<Lock> = {}): Lock => ({ id: 23, name: 'Front Door', roomId: 10, online: true, state: 'locked', canUnlock: true, needsPin: false, codeFormat: '', battery: null, changedBy: null, ...p });
function home(): ModelData {
  const m = emptyModel();
  m.loaded = true;
  m.rooms = [{ id: 10, name: 'Kitchen' }];
  m.lights = [{ id: 2, name: 'Pendant', roomId: 10, level: 0.5, on: true, online: true }];
  m.fans = [fan()]; m.covers = [cover(), garage]; m.locks = [lock()];
  m.switches = [{ id: 24, name: 'Coffee Maker', roomId: 10, online: true, on: false, deviceClass: 'outlet' }];
  m.thermostats = [{ id: 25, name: 'Hall', roomId: 10, currentTemp: 20.5, setpoint: 21, setpointHeat: null, setpointCool: null, mode: 'heat', action: 'heating', availableModes: ['off', 'heat'], units: 'C', step: 0.5, online: true }];
  return m;
}
const DEVICES: Favourite[] = [{ k: 'fan', id: 20 }, { k: 'cover', id: 21 }, { k: 'cover', id: 22 }, { k: 'lock', id: 23 }, { k: 'switch', id: 24 }, { k: 'thermostat', id: 25 }];
const HOUSE: Favourite[] = HOUSE_ACTIONS.map((action) => ({ k: 'house', action }));

describe('device and whole-house favourites', () => {
  it('round-trips every kind through storage', () => { expect(parseFavourites(serialiseFavourites([...DEVICES, ...HOUSE]))).toEqual([...DEVICES, ...HOUSE]); });
  it('skips unknown kinds, unsafe house actions and broken items without losing the others', () => {
    const raw = JSON.stringify([{ k: 'light', id: 2 }, { k: 'vacuum', id: 9 }, { k: 'house', action: 'unlockAll' }, { k: 'house', action: 'lightsOn' }, { k: 'house' }, { k: 'house', id: 1 }, 'x', 7, null, { k: 'lock', id: '23' }, { k: 'house', action: 'lockAll' }, { k: 'fan', id: 20 }]);
    expect(parseFavourites(raw)).toEqual([{ k: 'light', id: 2 }, { k: 'house', action: 'lockAll' }, { k: 'fan', id: 20 }]);
  });
  it('unknown items do not use up the places, valid ones stop at the maximum', () => {
    const items = [...Array.from({ length: 5 }, (_, i) => ({ k: 'new', id: i })), ...Array.from({ length: MAX_FAVOURITES + 2 }, (_, id) => ({ k: 'switch', id }))];
    expect(parseFavourites(JSON.stringify(items)).map((f) => f.k === 'switch' && f.id)).toEqual(Array.from({ length: MAX_FAVOURITES }, (_, i) => i));
  });
  it('house actions are equal by action, and duplicates are dropped', () => {
    expect(sameFav({ k: 'house', action: 'lockAll' }, { k: 'house', action: 'lockAll' })).toBe(true);
    expect(sameFav({ k: 'house', action: 'lockAll' }, { k: 'house', action: 'mediaOff' })).toBe(false);
    expect(parseFavourites('[{"k":"house","action":"lockAll"},{"k":"house","action":"lockAll"}]').length).toBe(1);
    expect(toggleFavourite(HOUSE, HOUSE[2])).toEqual(HOUSE.filter((_, i) => i !== 2));
  });
  it('resolves label, icon, state and what a tap does', () => {
    expect(resolveFavourites(DEVICES, home()).map((r) => [r.label, r.icon, r.state, r.active, r.tap])).toEqual([
      ['Ceiling Fan', 'fan', 'Med', true, 'toggle'], ['Shade', 'shade', 'Open 50%', true, 'popup'], ['Garage', 'garage', 'Closed', false, 'popup'],
      ['Front Door', 'lock', 'Locked', false, 'popup'], ['Coffee Maker', 'plug', 'Off', false, 'toggle'], ['Hall', 'thermo', '20.5°C · Heating', true, 'popup'],
    ]);
  });
  it('a lock says unlocked and jammed with its own icon and tone', () => {
    const m = home(), one = () => { const r = resolveFavourites([{ k: 'lock', id: 23 }], m)[0]; return [r.state, r.icon, r.tone]; };
    expect(one()).toEqual(['Locked', 'lock', undefined]);
    m.locks = [lock({ state: 'unlocked' })]; expect(one()).toEqual(['Unlocked', 'unlock', 'warn']);
    m.locks = [lock({ state: 'jammed' })]; expect(one()).toEqual(['Jammed', 'alert', 'bad']);
  });
  it('offers only the house actions with something to act on; a garage door is not a shade', () => {
    const m = home(); expect(houseActionsFor(m)).toEqual(['lightsOff', 'lockAll', 'shadesOpen', 'shadesClose']);
    m.covers = [garage]; m.locks = [];
    expect(houseActionsFor(m)).toEqual(['lightsOff']);
    expect(resolveFavourites(HOUSE, m).map((r) => r.label)).toEqual(['All lights off']);
  });
});

describe('tapping a favourite', () => {
  class Fake implements Transport {
    label = 'fake'; sent: string[] = []; h!: TransportHandlers;
    start(h: TransportHandlers) { this.h = h; }
    send(j: string) { this.sent.push(j); }
    stop() {}
  }
  const t = new Fake();
  vi.useFakeTimers();
  store.start(t);
  const sent = () => t.sent.map((s) => JSON.parse(s)).filter((c) => c.cmd !== 'hello');
  let app: Record<string, unknown> | null = null;
  const chips = () => [...document.querySelectorAll<HTMLButtonElement>('.fchip')];
  beforeEach(() => { localStorage.clear(); favourites.list = []; store.group = null; Object.assign(store.data, home()); t.h.onOnline(true); t.sent = []; ui.close(); });
  afterEach(async () => { if (app) await unmount(app); app = null; });

  it('locks, covers and thermostats only open their popup, also without the host', () => {
    for (const online of [true, false]) {
      store.online = online;
      for (const f of DEVICES.filter((x) => x.k === 'lock' || x.k === 'cover' || x.k === 'thermostat')) { favourites.run(f); expect(ui.popup).toEqual({ t: f.k, id: (f as { id: number }).id }); }
    }
    expect(sent()).toEqual([]);
  });
  it('fans and switches toggle; an offline fan opens its popup', () => {
    favourites.run({ k: 'fan', id: 20 }); favourites.run({ k: 'switch', id: 24 }); favourites.run({ k: 'switch', id: 24 });
    expect(sent()).toEqual([{ cmd: 'fan.power', id: 20, on: false }, { cmd: 'switch.on', id: 24 }, { cmd: 'switch.off', id: 24 }]);
    store.data.fans = [fan({ online: false })]; t.sent = [];
    favourites.run({ k: 'fan', id: 20 });
    expect(sent()).toEqual([]); expect(ui.popup).toEqual({ t: 'fan', id: 20 });
  });
  it('a house action runs on the whole home, and its chip shows the outcome', () => {
    favourites.list = [{ k: 'house', action: 'lockAll' }, { k: 'house', action: 'lightsOff' }];
    app = mount(FavouritesRow, { target: document.body }); flushSync();
    chips()[0].click(); flushSync();
    const cmd = sent()[0];
    expect(cmd).toEqual({ cmd: 'group.run', action: 'lockAll', scope: { all: true }, reqId: expect.any(String) });
    expect(chips().map((c) => [c.textContent!.trim(), c.disabled])).toEqual([['Working...', true], ['All lights off', true]]);
    t.h.onFrame('HP1|1|1|1|' + JSON.stringify({ v: 1, type: 'groupResult', reqId: cmd.reqId, total: 1, ok: 0, failed: [{ k: 'lock', id: 23, name: 'Front Door' }] })); flushSync();
    expect(chips()[0].textContent).toContain('Failed: Front Door'); expect(chips()[0].classList.contains('bad')).toBe(true);
  });
  it('a jammed lock chip carries the warning class', () => {
    store.data.locks = [lock({ state: 'jammed' })]; favourites.list = [{ k: 'lock', id: 23 }];
    app = mount(FavouritesRow, { target: document.body }); flushSync();
    expect(chips()[0].classList.contains('bad')).toBe(true); expect(chips()[0].textContent).toContain('Jammed');
  });
  it('without the host only the chips that open controls stay enabled', () => {
    favourites.list = DEVICES; store.online = false;
    app = mount(FavouritesRow, { target: document.body }); flushSync();
    expect(chips().filter((c) => !c.disabled).map((c) => c.dataset.fav)).toEqual(['cover', 'cover', 'lock', 'thermostat']);
  });
  it('the editor lists only sections with something in them and adds a house action', () => {
    store.data.fans = []; store.data.locks = [];
    app = mount(FavouritesEditor, { target: document.body }); flushSync();
    const titles = [...document.querySelectorAll('.grp .oh')].map((x) => x.textContent!.split(' (')[0]);
    expect(titles).toEqual(['Whole house', 'Lights', 'All lights off in a room', 'Switches', 'Shades, garage doors and gates', 'Thermostats']);
    [...document.querySelectorAll('button')].find((b) => b.textContent!.trim() === 'Close all shades')!.click(); flushSync();
    expect(favourites.list).toEqual([{ k: 'house', action: 'shadesClose' }]);
    expect(localStorage.getItem('fb_favourites')).toBe('[{"k":"house","action":"shadesClose"}]');
  });
});
