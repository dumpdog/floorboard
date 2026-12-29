import { describe, expect, it } from 'vitest';
import { applyDelta, applySnapshot, emptyModel, fmtTemp, formatTime, interpolatePosition, lightsOn, lightsOnIds, mediaStatus, modeLabel, roomNowPlaying, preferredMedia, roomThermostats, setpointText, stepSetpoint, activePlayers, focusRoom, avChoices, isAvRoom, mediaInUse, roomInUse, showAvChooser, tvRemoteAuto, playerPowerOff, alarmNavLabel } from './model';
import { planDeviceLabel, planRoomLabel } from './floorplan/a11y';
import type { Player, Snapshot, Thermostat } from './protocol';

const snap = (): Snapshot => ({
  v: 1, type: 'snapshot', seq: 10,
  rooms: [{ id: 1, name: 'Kitchen' }],
  lights: [{ id: 5, name: 'Ceiling', roomId: 1, level: 0, on: false, online: true }, { id: 6, name: 'Under', roomId: 1, level: 0.2, on: true, online: true }],
  scenes: [], players: [],
  media: [{ id: 9, roomId: 1, name: 'Kitchen', power: 'on', sourceId: 2, volume: 0.22, muted: false, volumeControl: 'discrete', sources: [{ id: 2, name: 'Radio' }] }],
});

describe('model', () => {
  it('applies a snapshot and counts lights', () => {
    const m = emptyModel(); applySnapshot(m, snap());
    expect(m.loaded).toBe(true); expect(lightsOn(m, 1)).toEqual({ on: 1, total: 2 }); expect(mediaStatus(m, 1)).toBe('Radio · 22%');
  });
  it('keeps the line-in sources of a v1.16 snapshot and applies source deltas to the player', () => {
    const m = emptyModel(); applySnapshot(m, snap());
    expect(m.sources).toEqual([]);   // an older host sends none
    const players = [{ id: 'sonos-1', name: 'Kitchen', kind: 'ha', online: true, state: 'playing', title: 'Turntable', sourceId: 'turntable', sourceIcon: 'turntable' } as unknown as Player];
    applySnapshot(m, { ...snap(), players, sources: [{ id: 'turntable', name: 'Turntable', kind: 'lineIn', icon: 'turntable' }] });
    expect(m.sources.map((x) => x.id)).toEqual(['turntable']);
    expect(applyDelta(m, { v: 1, type: 'delta', changes: [{ k: 'player', id: 'sonos-1', prop: 'sourceId', value: '' }] })).toBe('ok');
    expect(m.players[0].sourceId).toBe('');
  });
  it('applies deltas in order', () => {
    const m = emptyModel(); applySnapshot(m, snap());
    expect(applyDelta(m, { v: 1, type: 'delta', seq: 11, changes: [{ k: 'light', id: 5, prop: 'level', value: 0.3 }, { k: 'light', id: 5, prop: 'on', value: true }] })).toBe('ok');
    expect(m.lights[0].level).toBe(0.3); expect(m.seq).toBe(11);
  });
  it('ignores stale deltas, flags gaps and unknown ids, and tolerates unknown entity kinds', () => {
    const m = emptyModel(); applySnapshot(m, snap());
    expect(applyDelta(m, { v: 1, type: 'delta', seq: 10, changes: [{ k: 'light', id: 5, prop: 'level', value: 1 }] })).toBe('stale');
    expect(m.lights[0].level).toBe(0);
    expect(applyDelta(m, { v: 1, type: 'delta', seq: 11, changes: [{ k: 'future_kind', id: 1, prop: 'on', value: true }] })).toBe('ok');
    expect(m.seq).toBe(11);
    expect(applyDelta(m, { v: 1, type: 'delta', seq: 13, changes: [] })).toBe('gap');
    expect(applyDelta(m, { v: 1, type: 'delta', seq: 14, changes: [{ k: 'light', id: 99, prop: 'level', value: 1 }] })).toBe('unknown');
  });
  it('removes entities', () => {
    const m = emptyModel(); applySnapshot(m, snap());
    applyDelta(m, { v: 1, type: 'delta', seq: 11, changes: [{ k: 'light', id: 6, prop: '_removed', value: true }] });
    expect(m.lights.map((l) => l.id)).toEqual([5]);
  });
  it('needs a snapshot first', () => { expect(applyDelta(emptyModel(), { v: 1, type: 'delta', seq: 1, changes: [] })).toBe('notloaded'); });
  it('reports media states', () => {
    const m = emptyModel(); applySnapshot(m, snap());
    m.media[0].muted = true; expect(mediaStatus(m, 1)).toBe('Radio · muted');
    m.media[0].power = 'off'; expect(mediaStatus(m, 1)).toBe('Media off'); expect(mediaStatus(m, 2)).toBe('');
  });
});

describe('progress interpolation', () => {
  const p = (o: Partial<Player>): Player => ({ id: 'p', name: 'P', kind: 'player', online: true, state: 'playing', title: '', artist: '', album: '', artUrl: null, durationMs: 200000, positionMs: 10000, positionAt: 1000, shuffle: false, repeat: 'off', canNext: true, canPrev: true, volume: null, ...o });
  it('adds elapsed time while playing', () => { expect(interpolatePosition(p({}), 4000)).toBe(13000); });
  it('holds while paused', () => { expect(interpolatePosition(p({ state: 'paused' }), 99999)).toBe(10000); });
  it('clamps to the duration and never goes negative', () => {
    expect(interpolatePosition(p({}), 10_000_000)).toBe(200000); expect(interpolatePosition(p({ positionMs: -5, state: 'stopped' }), 0)).toBe(0);
  });
  it('formats time', () => { expect(formatTime(65000)).toBe('1:05'); expect(formatTime(0)).toBe('0:00'); });
});

const thermo = (o: Partial<Thermostat> = {}): Thermostat => ({
  id: 77, name: 'Therm-A', roomId: 1, currentTemp: 69, setpoint: null, setpointHeat: 69, setpointCool: 76, mode: 'auto',
  availableModes: ['off', 'heat', 'cool', 'auto'], units: 'F', step: 1, online: true, ...o,
});

describe('climate (STATE-BUS v1.3)', () => {
  it('loads thermostats from the snapshot, and an older snapshot without them still loads', () => {
    const m = emptyModel(); applySnapshot(m, { ...snap(), thermostats: [thermo()] });
    expect(roomThermostats(m, 1).map((t) => t.name)).toEqual(['Therm-A']); expect(roomThermostats(m, 2)).toEqual([]);
    const o = emptyModel(); applySnapshot(o, snap()); expect(o.thermostats).toEqual([]);
  });
  it('applies thermostat deltas, nulls and removals', () => {
    const m = emptyModel(); applySnapshot(m, { ...snap(), thermostats: [thermo()] });
    expect(applyDelta(m, { v: 1, type: 'delta', seq: 11, changes: [{ k: 'thermostat', id: 77, prop: 'setpointHeat', value: 70 }, { k: 'thermostat', id: 77, prop: 'mode', value: 'heat' }, { k: 'thermostat', id: 77, prop: 'availableModes', value: ['off', 'heat'] }] })).toBe('ok');
    expect(m.thermostats[0]).toMatchObject({ setpointHeat: 70, mode: 'heat', availableModes: ['off', 'heat'] });
    expect(applyDelta(m, { v: 1, type: 'delta', seq: 12, changes: [{ k: 'thermostat', id: 77, prop: 'currentTemp', value: null }] })).toBe('ok'); expect(m.thermostats[0].currentTemp).toBeNull();
    expect(applyDelta(m, { v: 1, type: 'delta', seq: 13, changes: [{ k: 'thermostat', id: 99, prop: 'mode', value: 'off' }] })).toBe('unknown');
    expect(applyDelta(m, { v: 1, type: 'delta', seq: 14, changes: [{ k: 'thermostat', id: 77, prop: '_removed', value: true }] })).toBe('ok'); expect(m.thermostats).toEqual([]);
  });
  it('formats temperatures, setpoints and modes', () => {
    expect(fmtTemp(69, 'F')).toBe('69°F'); expect(fmtTemp(21.54, 'C')).toBe('21.5°C'); expect(fmtTemp(null, 'F')).toBe('--');
    expect(setpointText(thermo())).toBe('Heat 69 · Cool 76'); expect(setpointText(thermo({ setpointHeat: null, setpointCool: null, setpoint: 21.5, units: 'C' }))).toBe('Setpoint 21.5');
    expect(setpointText(thermo({ setpointHeat: null, setpointCool: null }))).toBe('');
    expect(modeLabel('heat_cool')).toBe('Heat cool'); expect(modeLabel('')).toBe('');
  });
  it('steps setpoints by the step, snapped and clamped to a sane range', () => {
    expect(stepSetpoint(69, 1, 1, 'F')).toBe(70); expect(stepSetpoint(69.5, -1, 1, 'F')).toBe(69); expect(stepSetpoint(21, 1, 0.5, 'C')).toBe(21.5);
    expect(stepSetpoint(100, 1, 1, 'F')).toBe(100); expect(stepSetpoint(40, -1, 1, 'F')).toBe(40); expect(stepSetpoint(null, 1, 1, 'F')).toBe(71);
  });
});

describe('weather and room cards', () => {
  const wx = { id: 70, name: 'Home', condition: 'rainy', temperature: 7.1, unit: '°C', humidity: 94, windSpeed: 5.4, windUnit: 'km/h', pressure: 1003, pressureUnit: 'hPa', daily: [], hourly: [] };
  it('loads weather and applies whole-array forecast deltas', () => {
    const m = emptyModel(); applySnapshot(m, { ...snap(), weather: [wx] });
    expect(m.weather.length).toBe(1);
    const day = { time: '2026-12-08T00:00:00+00:00', condition: 'cloudy', high: 8, low: 2, precipitation: 0, precipitationProbability: 10 };
    expect(applyDelta(m, { v: 1, type: 'delta', seq: 11, changes: [{ k: 'weather', id: 70, prop: 'daily', value: [day] }, { k: 'weather', id: 70, prop: 'temperature', value: 8.2 }] })).toBe('ok');
    expect(m.weather[0].daily).toEqual([day]); expect(m.weather[0].temperature).toBe(8.2);
  });
  it('an older host has no weather', () => { const m = emptyModel(); applySnapshot(m, snap()); expect(m.weather).toEqual([]); });
  it('shows what a room plays: the player when the source is linked, else the source name', () => {
    const m = emptyModel(); applySnapshot(m, snap());
    expect(roomNowPlaying(m, 1)).toEqual({ room: 'Kitchen', title: 'Radio', subtitle: 'Kitchen', artUrl: null });
    m.media[0].sources = [{ id: 2, name: 'Plexamp', playerId: 'plexamp-1' }];
    m.players = [{ id: 'plexamp-1', name: 'Plexamp', kind: 'plexamp', online: true, state: 'playing', title: 'Song', artist: 'Band', album: '', artUrl: '/api/art/plexamp-1/abc', durationMs: 1, positionMs: 0, positionAt: 0, shuffle: false, repeat: 'off', canNext: false, canPrev: false, volume: null }];
    expect(roomNowPlaying(m, 1)).toEqual({ room: 'Kitchen', title: 'Song', subtitle: 'Band', artUrl: '/api/art/plexamp-1/abc' });
    m.media[0].power = 'off'; expect(roomNowPlaying(m, 1)).toBeNull();
  });
  it('lists the lights that are on', () => { const m = emptyModel(); applySnapshot(m, snap()); expect(lightsOnIds(m, 1)).toEqual([6]); });
});

describe('home focus', () => {
  const pl = (id: string, state: string, title = '', artist = '') => ({ id, name: id, kind: '', online: true, state, title, artist, album: '', artUrl: null, durationMs: 0, positionMs: 0, positionAt: 0, shuffle: false, repeat: 'off', canNext: true, canPrev: true, volume: null }) as never;
  it('lists every playing player, a group once, and one paused player only when nothing plays', () => {
    expect(activePlayers([pl('a', 'paused'), pl('b', 'playing', 'Song', 'X'), pl('c', 'playing', 'Song', 'X'), pl('d', 'playing', 'TV')]).map((p) => p.id)).toEqual(['b', 'd']);
    expect(activePlayers([pl('a', 'stopped'), pl('b', 'paused'), pl('c', 'paused')]).map((p) => p.id)).toEqual(['b']);
    expect(activePlayers([pl('a', 'stopped')])).toEqual([]);
  });
  it('keeps the last used room, else takes the room with the most lights on', () => {
    const m = emptyModel();
    m.rooms = [{ id: 1, name: 'A' }, { id: 2, name: 'B' }, { id: 3, name: 'Empty' }] as never;
    m.lights = [{ id: 1, name: 'l', roomId: 1, level: 0, on: false, online: true }, { id: 2, name: 'm', roomId: 2, level: 1, on: true, online: true }];
    expect(focusRoom(m, 1)).toBe(1);
    expect(focusRoom(m, null)).toBe(2);
    expect(focusRoom(m, 3)).toBe(2);
    expect(focusRoom(m, 99)).toBe(2);
    expect(focusRoom(emptyModel(), 1)).toBe(null);
    m.rooms[1]!.name = 'Unassigned';
    expect(focusRoom(m, null)).toBe(1);
    expect(focusRoom(m, 2)).toBe(2);
  });
});

describe('rooms with Home Assistant players (v1.14)', () => {
  const dev = (id: number, name: string, extra: object = {}) => ({ id, roomId: 1, name, power: 'on' as const, sourceId: 0, volume: 0, muted: false, volumeControl: 'none' as const, sources: [] as { id: number; name: string }[], ...extra });
  const player = (id: string, state: 'playing' | 'paused' | 'stopped', extra: object = {}) => ({ id, name: id, kind: 'ha', online: true, state, title: '', artist: '', album: '', artUrl: null, durationMs: 0, positionMs: 0, positionAt: 0, shuffle: false, repeat: 'off' as const, canNext: false, canPrev: false, volume: null, ...extra });
  const speaker = dev(1, 'Speaker', { canPower: false, deviceClass: 'speaker', playerId: 'spk' });
  const tv = dev(2, 'TV', { canPower: true, deviceClass: 'tv', playerId: 'tv' });
  const house = (media: ReturnType<typeof dev>[], players: ReturnType<typeof player>[]) => { const m = emptyModel(); applySnapshot(m, snap()); m.media = media; m.players = players; return m; };

  it('shows track and artist through the room\'s own playerId', () => {
    const m = house([speaker], [player('spk', 'playing', { title: 'Song', artist: 'Band' })]);
    expect(roomNowPlaying(m, 1)).toEqual({ room: 'Speaker', title: 'Song', subtitle: 'Band', artUrl: null });
  });
  it('shows the TV app, alone or under its title', () => {
    expect(roomNowPlaying(house([tv], [player('tv', 'playing', { appName: 'Netflix' })]), 1)).toMatchObject({ title: 'Netflix', subtitle: 'TV' });
    expect(roomNowPlaying(house([tv], [player('tv', 'playing', { title: 'Film', appName: 'Plex' })]), 1)).toMatchObject({ title: 'Film', subtitle: 'Plex' });
  });
  it('prefers the playing device, then the TV that is on, over an idle always-on speaker', () => {
    const idle = player('spk', 'paused', { title: 'Old song' });
    expect(roomNowPlaying(house([speaker, tv], [idle, player('tv', 'playing', { title: 'Film' })]), 1)?.room).toBe('TV');
    expect(roomNowPlaying(house([speaker, tv], [idle, player('tv', 'paused', { title: 'Film' })]), 1)?.room).toBe('TV');
    expect(roomNowPlaying(house([tv, speaker], [player('spk', 'playing', { title: 'Song' }), player('tv', 'paused', { title: 'Film' })]), 1)?.room).toBe('Speaker');
  });
  it('opens a room on the playing device, else the one switched on, else the first', () => {
    expect(preferredMedia(house([tv, speaker], [player('spk', 'playing')]), 1)).toBe(1);
    expect(preferredMedia(house([speaker, tv], []), 1)).toBe(2);
    expect(preferredMedia(house([speaker, { ...tv, power: 'off' as never }], []), 1)).toBe(1);
    expect(preferredMedia(house([], []), 1)).toBeNull();
  });

  const tvSource = { sourceId: 3, sources: [{ id: 3, name: 'tv' }] };
  const echo = dev(1, 'Speaker', { canPower: false, deviceClass: 'speaker', playerId: 'spk', ...tvSource });
  const off = { power: 'off' as never };

  it('takes the TV over a speaker that only plays its sound', () => {
    expect(preferredMedia(house([echo, tv], [player('spk', 'playing')]), 1)).toBe(2);
  });
  it('keeps the playing speaker on its TV source when no TV is on, and when it plays something else', () => {
    expect(preferredMedia(house([{ ...tv, ...off }, echo], [player('spk', 'playing')]), 1)).toBe(1);
    expect(preferredMedia(house([tv, { ...echo, sourceId: 4, sources: [{ id: 4, name: 'Radio' }] }], [player('spk', 'playing')]), 1)).toBe(1);
  });
  it('lets a playing TV on its own TV source win as usual', () => {
    expect(preferredMedia(house([speaker, { ...tv, ...tvSource }], [player('tv', 'playing')]), 1)).toBe(2);
  });
  it('prefers a TV that is on over another device that is on, whatever the order', () => {
    const amp = dev(3, 'Amp', { canPower: true, deviceClass: 'receiver' });
    expect(preferredMedia(house([amp, tv], []), 1)).toBe(2);
    expect(preferredMedia(house([amp, { ...tv, ...off }], []), 1)).toBe(3);
  });
  it('takes a device that is switched on over a paused speaker', () => {
    expect(preferredMedia(house([speaker, tv], [player('spk', 'paused')]), 1)).toBe(2);
  });
  it('takes a paused speaker over a TV that is off, and ignores an offline player', () => {
    expect(preferredMedia(house([{ ...tv, ...off }, speaker], [player('spk', 'paused')]), 1)).toBe(1);
    expect(preferredMedia(house([{ ...tv, ...off }, speaker], [player('spk', 'paused', { online: false })]), 1)).toBe(2);
  });
  it('falls back to the first device', () => {
    expect(preferredMedia(house([{ ...tv, ...off }, speaker], []), 1)).toBe(2);
  });
});

describe('Watch / Listen rooms (v1.15)', () => {
  const dev = (id: number, name: string, extra: object = {}) => ({ id, roomId: 1, name, power: 'on' as const, sourceId: 0, volume: 0, muted: false, volumeControl: 'none' as const, sources: [] as { id: number; name: string }[], ...extra });
  const player = (id: string, state: 'playing' | 'paused' | 'stopped', extra: object = {}): Player => ({ id, name: id, kind: 'ha', online: true, state, title: '', artist: '', album: '', artUrl: null, durationMs: 0, positionMs: 0, positionAt: 0, shuffle: false, repeat: 'off', canNext: false, canPrev: false, volume: null, ...extra });
  const speaker = dev(1, 'Speaker', { canPower: false, deviceClass: 'speaker', playerId: 'spk' });
  const tv = dev(2, 'TV', { canPower: true, deviceClass: 'tv', playerId: 'tv', power: 'off' });
  const house = (media: ReturnType<typeof dev>[], players: Player[]) => { const m = emptyModel(); applySnapshot(m, snap()); m.media = media; m.players = players; return m; };
  const screensaver = player('tv', 'stopped', { appName: 'Aerial Views', appId: 'com.neilturner.aerialviews', tvIdle: true, hasRemote: true });

  it('knows an audio+video room', () => {
    expect(isAvRoom(house([speaker, tv], []), 1)).toBe(true);
    expect(isAvRoom(house([speaker], []), 1)).toBe(false);
    expect(isAvRoom(house([tv], []), 1)).toBe(false);
  });
  it('shows the chooser when nothing plays and the TV is off or on a screensaver', () => {
    const quiet = player('spk', 'stopped');
    expect(showAvChooser(house([speaker, tv], [quiet, screensaver]), 1, null)).toBe(true);
    expect(showAvChooser(house([speaker, { ...tv, power: 'on' as const }], [quiet, screensaver]), 1, null)).toBe(true);
    expect(showAvChooser(house([speaker, tv], []), 1, null)).toBe(true);
  });
  it('shows no chooser in a room that is not audio+video', () => {
    expect(showAvChooser(house([speaker], [player('spk', 'stopped')]), 1, null)).toBe(false);
    expect(showAvChooser(house([tv], []), 1, null)).toBe(false);
  });
  it('shows no chooser once something plays, a TV is in use, or a device was picked', () => {
    expect(showAvChooser(house([speaker, tv], [player('spk', 'playing', { title: 'Song' }), screensaver]), 1, null)).toBe(false);
    expect(showAvChooser(house([speaker, tv], [player('spk', 'paused', { title: 'Song' })]), 1, null)).toBe(false);
    expect(showAvChooser(house([speaker, { ...tv, power: 'on' as const }], [player('tv', 'stopped', { appName: 'Netflix' })]), 1, null)).toBe(false);
    expect(showAvChooser(house([speaker, { ...tv, power: 'on' as const }], []), 1, null)).toBe(false);
    expect(showAvChooser(house([speaker, tv], []), 1, 2)).toBe(false);
  });
  it('does not count a paused player without media, an offline player or a screensaver as playing', () => {
    expect(roomInUse(house([speaker, tv], [player('spk', 'paused')]), 1)).toBe(false);
    expect(roomInUse(house([speaker, tv], [player('spk', 'playing', { title: 'Song', online: false })]), 1)).toBe(false);
    expect(roomInUse(house([tv], [player('tv', 'playing', { title: 'Aerial Views', tvIdle: true })]), 1)).toBe(false);
  });
  it('a switched-on speaker with a stopped player is not in use; without a player it is', () => {
    const sw = dev(3, 'Radio', { deviceClass: 'speaker', canPower: true, playerId: 'r' });
    expect(mediaInUse(house([sw], [player('r', 'stopped')]), sw)).toBe(false);
    expect(mediaInUse(house([dev(4, 'Amp', { canPower: true })], []), dev(4, 'Amp', { canPower: true }))).toBe(true);
  });
  it('points the buttons at the TV and a speaker', () => {
    const c = avChoices(house([speaker, tv], []), 1);
    expect(c.watch?.id).toBe(2); expect(c.listen?.id).toBe(1);
  });
  it('opens the remote while nothing rich plays on a TV with a remote, not while a film plays', () => {
    expect(tvRemoteAuto(screensaver)).toBe(true);
    expect(tvRemoteAuto(player('tv', 'stopped', { hasRemote: true, appName: 'Netflix' }))).toBe(true);
    expect(tvRemoteAuto(player('tv', 'playing', { hasRemote: true, title: 'Film' }))).toBe(false);
    expect(tvRemoteAuto(player('tv', 'stopped'))).toBe(false);
    expect(tvRemoteAuto(undefined)).toBe(false);
  });
  it('does not call a screensaver now playing', () => {
    expect(roomNowPlaying(house([{ ...tv, power: 'on' as const }], [player('tv', 'stopped', { appName: 'Aerial Views', tvIdle: true })]), 1)).toBeNull();
  });
});

describe('playerPowerOff', () => {
  const dev = (id: number, name: string, extra: object = {}) => ({ id, roomId: 1, name, power: 'on' as const, sourceId: 0, volume: 0, muted: false, volumeControl: 'none' as const, sources: [] as { id: number; name: string; playerId?: string }[], ...extra });
  const player = (id: string, state: 'playing' | 'paused' | 'stopped', extra: object = {}): Player => ({ id, name: id, kind: 'ha', online: true, state, title: '', artist: '', album: '', artUrl: null, durationMs: 0, positionMs: 0, positionAt: 0, shuffle: false, repeat: 'off', canNext: false, canPrev: false, volume: null, ...extra });
  const house = (media: ReturnType<typeof dev>[], players: Player[]) => { const m = emptyModel(); applySnapshot(m, snap()); m.media = media; m.players = players; return m; };
  const speaker = dev(1, 'Speaker', { canPower: false, deviceClass: 'speaker', playerId: 'spk' });
  const tv = dev(2, 'TV', { canPower: true, deviceClass: 'tv', playerId: 'tv' });

  it('switches off a TV that has power control and is on', () => {
    expect(playerPowerOff(house([tv], [player('tv', 'playing')]), player('tv', 'playing'))).toEqual({ rooms: [2], stopPlayer: false });
  });
  it('switches off every source based zone that plays the player', () => {
    const src = () => ({ id: 7, name: 'Radio', playerId: 'pl' });
    const zones = [dev(10, 'Zone A', { sourceId: 7, sources: [src()] }), dev(11, 'Zone B', { sourceId: 7, sources: [src()] }), dev(12, 'Zone C', { power: 'off', sourceId: 7, sources: [src()] }), dev(13, 'Zone D', { sourceId: 8, sources: [src(), { id: 8, name: 'Other', playerId: 'x' }] })];
    const p = player('pl', 'playing');
    expect(playerPowerOff(house(zones, [p]), p)).toEqual({ rooms: [10, 11], stopPlayer: false });
  });
  it('does not list a room twice', () => {
    const own = dev(10, 'Zone A', { canPower: true, playerId: 'pl', sourceId: 7, sources: [{ id: 7, name: 'Radio', playerId: 'pl' }] });
    const p = player('pl', 'playing');
    expect(playerPowerOff(house([own], [p]), p)).toEqual({ rooms: [10], stopPlayer: false });
  });
  it('turns off the TV of the room when an always-on speaker carries its source', () => {
    const spk = { ...speaker, sourceId: 5, sources: [{ id: 5, name: 'TV' }] };
    const p = player('spk', 'playing');
    expect(playerPowerOff(house([spk, tv], [p]), p)).toEqual({ rooms: [2], stopPlayer: false });
  });
  it('turns off the TV of the room when an always-on speaker plays a TV app', () => {
    const p = player('spk', 'playing', { appName: 'Streaming' });
    expect(playerPowerOff(house([speaker, tv], [p]), p)).toEqual({ rooms: [2], stopPlayer: false });
  });
  it('ignores TVs in other rooms and TVs that are off', () => {
    const p = player('spk', 'playing', { appName: 'Streaming' });
    expect(playerPowerOff(house([speaker, { ...tv, roomId: 2 }], [p]), p)).toEqual({ rooms: [], stopPlayer: true });
    expect(playerPowerOff(house([speaker, { ...tv, power: 'off' as 'on' }], [p]), p)).toEqual({ rooms: [], stopPlayer: true });
  });
  it('stops an always-on speaker playing music or a line-in', () => {
    const music = player('spk', 'playing', { title: 'Song' });
    expect(playerPowerOff(house([speaker, tv], [music]), music)).toEqual({ rooms: [], stopPlayer: true });
    const lineIn = player('spk', 'paused', { title: 'Turntable', sourceId: 'turntable' });
    expect(playerPowerOff(house([speaker], [lineIn]), lineIn)).toEqual({ rooms: [], stopPlayer: true });
  });
  it('stops a standalone player that plays, and has nothing to do when it is stopped', () => {
    const playing = player('solo', 'playing', { title: 'Song' });
    expect(playerPowerOff(house([], [playing]), playing)).toEqual({ rooms: [], stopPlayer: true });
    const stopped = player('solo', 'stopped');
    expect(playerPowerOff(house([], [stopped]), stopped)).toEqual({ rooms: [], stopPlayer: false });
  });
  it('has nothing to do for an offline or idle always-on speaker', () => {
    const off = player('spk', 'playing', { online: false });
    expect(playerPowerOff(house([speaker], [off]), off)).toEqual({ rooms: [], stopPlayer: false });
    const idle = player('spk', 'stopped');
    expect(playerPowerOff(house([speaker, tv], [idle]), idle)).toEqual({ rooms: [], stopPlayer: false });
  });
});

describe('accessible names', () => {
  it('puts the alarm state into the Security name', () => {
    expect(alarmNavLabel([{ state: 'disarmed', online: true }])).toBe('Security');
    expect(alarmNavLabel([{ state: 'armed_away', online: true }])).toBe('Security, armed away');
    expect(alarmNavLabel([{ state: 'arming', online: true }])).toBe('Security, arming');
    expect(alarmNavLabel([{ state: 'pending', online: true }])).toBe('Security, entry delay');
    expect(alarmNavLabel([{ state: 'armed_home', online: true }, { state: 'triggered', online: true }])).toBe('Security, triggered');
    expect(alarmNavLabel([{ state: 'triggered', online: false }])).toBe('Security');
  });
  it('names plan rooms and devices with their live state', () => {
    const m = emptyModel();
    applySnapshot(m, snap());
    const dev = (kind: 'light' | 'media', name: string, id: number | null) => ({ index: 0, id, map: { kind, name, x: 0, y: 0, floorId: 'f' } });
    expect(planDeviceLabel(dev('light', 'Under', 6), m)).toBe('Under, on 20%');
    expect(planDeviceLabel(dev('light', 'Ceiling', 5), m)).toBe('Ceiling, off');
    expect(planDeviceLabel(dev('media', 'Speaker', 9), m)).toBe('Speaker, on');
    expect(planDeviceLabel(dev('light', 'Gone', null), m)).toBe('Gone, not found');
    expect(planRoomLabel('Kitchen', 1, m)).toBe('Kitchen, 1 of 2 lights on');
  });
});

import { fanLight, fanSpeedSteps, fanStateText, roomFans } from './model';
import type { Fan } from './protocol';

const fan = (o: Partial<Fan> = {}): Fan => ({ id: 30, name: 'Ceiling Fan', roomId: 1, on: false, percentage: 0, percentageStep: 100 / 3, canSpeed: true, presetMode: '', presetModes: [], oscillating: null, direction: null, lightId: 6, online: true, ...o });

describe('fans (v1.17)', () => {
  it('takes fans from the snapshot, and none from an older host', () => {
    const m = emptyModel(); applySnapshot(m, { ...snap(), fans: [fan(), fan({ id: 31, roomId: 2 })] });
    expect(roomFans(m, 1).map((f) => f.id)).toEqual([30]);
    const o = emptyModel(); applySnapshot(o, snap()); expect(o.fans).toEqual([]);
  });
  it('applies fan deltas and removal', () => {
    const m = emptyModel(); applySnapshot(m, { ...snap(), fans: [fan()] });
    expect(applyDelta(m, { v: 1, type: 'delta', seq: m.seq + 1, changes: [{ k: 'fan', id: 30, prop: 'percentage', value: 67 }] })).toBe('ok');
    expect(m.fans[0].percentage).toBe(67);
    applyDelta(m, { v: 1, type: 'delta', seq: m.seq + 1, changes: [{ k: 'fan', id: 30, prop: '_removed', value: true }] });
    expect(m.fans).toEqual([]);
  });
  it('finds the light of a fan: name override first, else the linked one', () => {
    const m = emptyModel(); applySnapshot(m, snap());
    expect(fanLight(m, fan())?.id).toBe(6);
    expect(fanLight(m, fan(), ' ceiling ')?.id).toBe(5);
    expect(fanLight(m, fan(), 'No such light')?.id).toBe(6);
    expect(fanLight(m, fan({ lightId: null }))).toBeUndefined();
    m.rooms.push({ id: 9, name: 'Den' }); m.lights.push({ id: 7, name: 'Ceiling', roomId: 9, level: 0, on: false, online: true });
    expect(fanLight(m, fan(), 'Ceiling', 'den')?.id).toBe(7);
    expect(fanLight(m, fan(), 'Ceiling')?.id).toBe(5);
  });
  it('names 2 and 3 speeds, numbers 4 to 6, and has none when continuous', () => {
    expect(fanSpeedSteps(fan()).map((s) => [s.label, s.pct])).toEqual([['Low', 33], ['Med', 67], ['High', 100]]);
    expect(fanSpeedSteps(fan({ percentageStep: 50 })).map((s) => s.pct)).toEqual([50, 100]);
    expect(fanSpeedSteps(fan({ percentageStep: 25 })).map((s) => s.pct)).toEqual([25, 50, 75, 100]);
    expect(fanSpeedSteps(fan({ percentageStep: 100 / 6 })).length).toBe(6);
    expect(fanSpeedSteps(fan({ percentageStep: 1 }))).toEqual([]);
    expect(fanSpeedSteps(fan({ canSpeed: false }))).toEqual([]);
  });
  it('describes the state', () => {
    expect(fanStateText(fan({ online: false, on: true }))).toBe('Offline');
    expect(fanStateText(fan())).toBe('Off');
    expect(fanStateText(fan({ on: true, percentage: 66 }))).toBe('Med');
    expect(fanStateText(fan({ on: true, percentage: 42, percentageStep: 1 }))).toBe('42%');
    expect(fanStateText(fan({ on: true, percentage: 100, canSpeed: false }))).toBe('On');
  });
});
