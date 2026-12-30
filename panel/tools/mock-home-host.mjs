// Mock Floorboard host with a full invented house for working on layouts: `node tools/mock-home-host.mjs [port] [fixtureDir]` (default 8095, tools/fixtures/three-floors).
// Like mock-floors-host.mjs (same rooms and plan), plus many lights (some with very long names, for the Devices page), scenes, media rooms,
// two thermostats, two players (one playing, with generated cover art at /api/art/<id>), a weather entity, an alarm, two cameras with detections (drawn snapshots and a moving live picture)
// and doors on the ground floor that are linked to locks. Handles light.*, fan.*, switch.*, lock.*, scene.recall, group.run,
// player.transport, player.audio, player.tvKey, media.power / volume / mute and climate.*; everything else is ignored. Serves the built panel from ../dist (run `npm run build` first). No real data.
import http from 'node:http';
import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import zlib from 'node:zlib';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const port = Number(process.argv[2] || 8095);
const fixture = path.resolve(process.argv[3] || path.join(here, 'fixtures', 'three-floors'));
const names = ['Living Room', 'Kitchen', 'Office', 'Bedroom', 'Bathroom', 'Loft', 'Guest Room', 'Study', 'Rec Room', 'Laundry', 'Garden Shed'];
const rooms = names.map((name, i) => ({ id: i + 11, name }));   // not 1: that is the host's room for devices without an area
const roomId = (n) => rooms.find((r) => r.name === n).id;
const lightDefs = [['Living Room Lights', 'Living Room', 1], ['Kitchen Pendant', 'Kitchen', 0], ['Office Lamp', 'Office', 0], ['Bedroom Lamp', 'Bedroom', 0], ['Bathroom Light', 'Bathroom', 0],
  ['Loft Lamp', 'Loft', 1], ['Guest Room Light', 'Guest Room', 0], ['Study Lamp', 'Study', 0], ['Rec Room Lights', 'Rec Room', 0], ['Laundry Light', 'Laundry', 0], ['Shed Light', 'Garden Shed', 0]];
const extraLights = [['Plug-In Outlet Switch', 'Living Room', 0], ['Dining Table Light', 'Living Room', 1], ['Floor Lamp', 'Living Room', 0], ['dimmer_unit_0000000000A1 Ceiling Fixture', 'Living Room', 0],
  ['Under Cabinet', 'Kitchen', 1], ['Island Pendants', 'Kitchen', 1], ['Sink Spot', 'Kitchen', 0], ['Hallway Strip', 'Kitchen', 0], ['Desk Strip', 'Office', 1], ['Bookshelf', 'Office', 0], ['Bedside Left', 'Bedroom', 0], ['Bedside Right', 'Bedroom', 1], ['Mirror', 'Bathroom', 0]];
const lights = [...lightDefs, ...extraLights].map(([name, room, on], i) => ({ id: 100 + i, name, roomId: roomId(room), level: on ? 0.8 : 0, on: !!on, online: true }));
// v1.23: a white + colour light with effects, and one that is off
const colorProps = { colorModes: ['ct', 'hs'], kelvin: null, kelvinMin: 2000, kelvinMax: 6500, hs: null, effect: '', effects: ['Rainbow', 'Candle', 'Fireplace', 'Slow Fade', 'Aurora', 'Party'] };
const colorOf = new Map();   // what a light goes back to when it is switched on again
for (const [name, c] of [['Under Cabinet', { kelvin: 2700, hs: [28.4, 65.2] }], ['Bedside Left', { hs: [255, 85] }]]) {
  const l = lights.find((x) => x.name === name); Object.assign(l, colorProps, l.on ? c : {}); colorOf.set(l.id, { kelvin: null, hs: null, effect: '', ...c });
}
const scenes = [['Movie Night', 'Living Room'], ['Bright', 'Living Room'], ['Cooking', 'Kitchen'], ['Focus', 'Office'], ['Goodnight', 'Bedroom']].map(([name, room], i) => ({ id: 300 + i, name, roomId: roomId(room), type: 'scene', active: i === 0, lastTriggered: Date.now() - [25 * 60000, 0, 3 * 3600000, 0, 0][i] }));
for (const s of scenes) if (!['Movie Night', 'Cooking'].includes(s.name)) s.lastTriggered = 0;   // v1.27: never used
// quick actions (v1.21): a script that asks for confirmation and runs for 4 s, and a button; both without a room
scenes.push({ id: 320, name: 'Close Up The House', roomId: 0, type: 'script', active: false, confirm: true, running: false }, { id: 321, name: 'Doorbell Chime', roomId: 0, type: 'button', active: false, confirm: false, running: false });
const srcs = [{ id: 1, name: 'Living Room Plexamp', playerId: 'plex-1' }, { id: 2, name: 'Radio' }];
const media = [['Living Room Speaker', 'Living Room'], ['Kitchen Speaker', 'Kitchen']].map(([name, room], i) => ({ id: 400 + i, roomId: roomId(room), name, power: i === 0 ? 'on' : 'off', sourceId: i === 0 ? 1 : 0, volume: 0.35, muted: false, volumeControl: 'discrete', canMute: true, sources: srcs, groupId: '' }));
// An audio+video room (TV with an Android TV remote on its screensaver, plus a speaker, nothing playing): the Watch / Listen chooser and the remote.
media.push({ id: 410, roomId: roomId('Bedroom'), name: 'Bedroom TV', power: 'off', sourceId: 0, volume: 0, muted: false, volumeControl: 'relative', canVolume: false, canVolumeStep: true, canMute: true, canPower: true, canGroup: false, deviceClass: 'tv', playerId: 'tv-bed', groupId: '', sources: [] },
  { id: 411, roomId: roomId('Bedroom'), name: 'Bedroom Speaker', power: 'on', sourceId: 0, volume: 0.3, muted: false, volumeControl: 'discrete', canVolume: true, canMute: true, canPower: false, canGroup: true, deviceClass: 'speaker', playerId: 'spk-bed', groupId: '', sources: [] });
const thermoDefs = [['Living Room', 'Living Room', 21.5, ['off', 'heat', 'cool', 'auto'], 'single'], ['Kitchen / Pantry Hallway Thermostat', 'Kitchen', 20, ['off', 'heat'], 'single'], ['Bedroom Thermostat', 'Bedroom', 19.5, ['off', 'heat', 'cool', 'auto', 'fan'], 'pair'], ['Loft', 'Loft', 22, ['heat'], 'single'], ['Office Heat Pump', '', 23, ['off', 'heat', 'cool', 'auto', 'fan', 'dry'], 'pair']];
const nThermos = Math.min(thermoDefs.length, Math.max(1, Number(process.env.FB_MOCK_THERMOS || 2)));   // FB_MOCK_THERMOS=1..5: differing mode counts, single and heat/cool setpoints
const thermostats = thermoDefs.slice(0, nThermos).map(([name, room, t, modes, kind], i) => ({ id: 500 + i, name, roomId: room ? roomId(room) : 0, currentTemp: t, setpoint: kind === 'pair' ? null : 21, setpointHeat: kind === 'pair' ? 20 : null, setpointCool: kind === 'pair' ? 24 : null, mode: modes.includes('heat') ? 'heat' : modes[0], availableModes: modes, units: 'C', step: 0.5, online: true, action: i === 0 ? 'heating' : 'idle', humidity: 44 + i * 2, fanMode: i === 0 ? 'auto' : '', fanModes: i === 0 ? ['auto', 'low', 'medium', 'high'] : [], presetMode: i === 0 ? 'home' : '', presetModes: i === 0 ? ['home', 'away', 'eco'] : [], swingMode: '', swingModes: [], minTemp: 10, maxTemp: 30 }));
const players = [{ id: 'plex-1', name: 'Living Room Plexamp', kind: 'plexamp', online: true, state: 'playing', title: 'Slow Light Over The Water', artist: 'The Paper Lanterns', album: 'Harbour Songs', artUrl: process.env.FB_MOCK_ART === 'none' ? '' : process.env.FB_MOCK_ART === 'tall' ? '/api/art/tall' : '/api/art/plex-1', durationMs: 214000, positionMs: 61000, positionAt: Date.now(), shuffle: false, repeat: 'off', canNext: true, canPrev: true, volume: 0.35 },
  // a Sonos speaker; the Turntable (a Sonos Port line-in) is a SOURCE on it (see `sources`), not a player and not a media room
  { id: 'sonos-1', name: 'Kitchen Sonos', kind: 'ha', online: true, state: 'stopped', title: '', artist: '', album: '', artUrl: '', durationMs: 0, positionMs: 0, positionAt: Date.now(), shuffle: false, repeat: 'off', canNext: false, canPrev: false, volume: 0.3, sourceId: '', sourceIcon: '',
    audio: [{ key: 'bass', label: 'Bass', type: 'number', value: 2, min: -10, max: 10, step: 1 }, { key: 'treble', label: 'Treble', type: 'number', value: -1, min: -10, max: 10, step: 1 },
      { key: 'loudness', label: 'Loudness', type: 'bool', value: true }, { key: 'night_sound', label: 'Night sound', type: 'bool', value: false },
      { key: 'speech_enhancement', label: 'Speech enhancement', type: 'select', value: 'low', options: ['off', 'low', 'medium', 'high', 'max'] }] }];
const sources = [{ id: 'turntable', name: 'Turntable', kind: 'lineIn', icon: 'turntable' }];
const idleBase = { kind: 'ha', online: true, state: 'stopped', title: '', artist: '', album: '', artUrl: '', durationMs: 0, positionMs: 0, positionAt: Date.now(), shuffle: false, repeat: 'off', canNext: false, canPrev: false };
players.push({ ...idleBase, id: 'tv-bed', name: 'Bedroom TV', volume: null, appId: 'com.neilturner.aerialviews', appName: 'Aerial Views', hasRemote: true, tvIdle: true,
  tvApps: [{ name: 'YouTube', app: 'com.google.android.youtube.tv' }, { name: 'Plex', app: 'com.plexapp.android' }, { name: 'Local Radio', app: 'com.example.radio' }] },
  { ...idleBase, id: 'spk-bed', name: 'Bedroom Speaker', volume: 0.3, appId: '', appName: '' });
const weather = [{ id: 600, name: 'Home', condition: 'partlycloudy', temperature: 18.4, unit: 'C', humidity: 62, windSpeed: 14, windUnit: 'km/h', pressure: 1014, pressureUnit: 'hPa',
  daily: Array.from({ length: 6 }, (_, i) => ({ time: new Date(Date.now() + i * 86400000).toISOString(), condition: ['sunny', 'partlycloudy', 'rainy', 'cloudy', 'sunny', 'sunny'][i], high: 20 - i, low: 11 - i, precipitation: null, precipitationProbability: i === 2 ? 70 : 10 })),
  hourly: Array.from({ length: 24 }, (_, i) => ({ time: new Date(Date.now() + i * 3600000).toISOString(), condition: i < 8 ? 'partlycloudy' : 'cloudy', temperature: 18 - Math.round(i / 4), precipitationProbability: 10 })) }];
const alarms = [{ id: 700, name: 'House', roomId: roomId('Living Room'), online: true, state: 'disarmed', codeFormat: 'number', codeArmRequired: true, modes: ['away', 'home', 'night'], changedBy: null }];
// a 3-speed ceiling fan with an on/off light (one device), and a fan with everything: continuous speed, presets, oscillation, direction and a dimmable light
lights.push({ id: 180, name: 'Bedroom Fan Light', roomId: roomId('Bedroom'), level: 0, on: false, online: true, dimmable: false });
const fanBase = { on: true, canSpeed: true, presetMode: '', presetModes: [], oscillating: null, direction: null, online: true };
const fans = [{ ...fanBase, id: 800, name: 'Ceiling Fan', roomId: roomId('Bedroom'), percentage: 33, percentageStep: 100 / 3, lightId: 180 },
  { ...fanBase, id: 801, name: 'Office Fan', roomId: roomId('Office'), percentage: 60, percentageStep: 1, presetMode: 'auto', presetModes: ['auto', 'sleep', 'breeze'], oscillating: true, direction: 'forward', lightId: lights.find((l) => l.name === 'Office Lamp').id }];
const locks = [
  { id: 900, name: 'Front Door', roomId: roomId('Kitchen'), online: true, state: 'locked', canUnlock: true, needsPin: false, codeFormat: '', battery: 92, changedBy: 'Keypad' },
  { id: 901, name: 'Back Door', roomId: roomId('Living Room'), online: true, state: 'jammed', canUnlock: true, needsPin: false, codeFormat: '', battery: 18, changedBy: 'Manual' },
  { id: 902, name: 'Side Gate', roomId: roomId('Garden Shed'), online: true, state: 'locked', canUnlock: true, needsPin: true, codeFormat: 'number', battery: null, changedBy: null },   // PIN 1234
  { id: 903, name: 'Cellar Door', roomId: roomId('Laundry'), online: true, state: 'unlocked', canUnlock: false, needsPin: false, codeFormat: '', battery: 55, changedBy: null },
];
const covers = [
  { id: 950, name: 'Living Room Shade', roomId: roomId('Living Room'), online: true, deviceClass: 'shade', state: 'open', position: 75, tilt: null, canOpen: true, canClose: true, canStop: true, canPosition: true, canTilt: false, guarded: false, canOpenAccess: false, needsPin: false },
  { id: 953, name: 'Living Room Drapes', roomId: roomId('Living Room'), online: true, deviceClass: 'curtain', state: 'closed', position: null, tilt: null, canOpen: true, canClose: true, canStop: false, canPosition: false, canTilt: false, guarded: false, canOpenAccess: false, needsPin: false },
  { id: 951, name: 'Office Blinds', roomId: roomId('Office'), online: true, deviceClass: 'blind', state: 'open', position: 50, tilt: 45, canOpen: true, canClose: true, canStop: true, canPosition: true, canTilt: true, guarded: false, canOpenAccess: false, needsPin: false },
  { id: 952, name: 'Garage Door', roomId: roomId('Garden Shed'), online: true, deviceClass: 'garage', state: 'closed', position: 0, tilt: null, canOpen: true, canClose: true, canStop: true, canPosition: false, canTilt: false, guarded: true, canOpenAccess: process.env.FB_MOCK_NO_ACCESS !== '1', needsPin: process.env.FB_MOCK_PIN === '1' },
];
const switches = [   // plain on/off outlets (v1.25)
  { id: 970, name: 'Coffee Maker', roomId: roomId('Kitchen'), online: true, on: true, deviceClass: 'outlet' },
  { id: 971, name: 'Washer Outlet', roomId: roomId('Laundry'), online: true, on: false, deviceClass: 'outlet' },
];
for (const [list, dom] of [[locks, 'lock'], [covers, 'cover']]) for (const x of list) x.entityId = dom + '.' + x.name.toLowerCase().replace(/ /g, '_');
// cameras with detections (v1.26): someone at the porch now and a parcel 4 minutes ago; a car 9 minutes ago in the driveway, an animal hours ago
const ago = (min) => Date.now() - min * 60000;
const camera = (id, name, room, detections) => ({ id, name, roomId: roomId(room), online: true, state: 'streaming', stream: true, snapshotUrl: `/api/camera/${id}/snapshot`, streamUrl: `/api/camera/${id}/mjpeg`, detections });
const det = (type, on, changed) => ({ type, on, changed });
const cameras = [
  camera(990, 'Front Porch', 'Kitchen', [det('person', true, ago(0.5)), det('package', false, ago(4)), det('motion', true, ago(0.5))]),
  camera(991, 'Driveway', 'Garden Shed', [det('person', false, 0), det('vehicle', false, ago(9)), det('animal', false, ago(200)), det('motion', false, ago(9))]),
];
const coverTimers = new Map();
let seq = 1, rev = 1;
let planJson = fs.readFileSync(path.join(fixture, 'floorplan.json'), 'utf8');
if (!process.argv[3]) {   // the default house: doors with a lock (by entity id and by name), one without
  const door = (id, type, x, y, angle, more) => ({ id, type, floorId: 'ground', x, y, angle, length: 60, ...more });
  planJson = JSON.stringify({ ...JSON.parse(planJson), openings: [
    door('front', 'door-exterior', 590, 40, 0, { label: 'Front door', lock: 'Front Door', lockEntity: 'lock.front_door' }),
    door('back', 'door-exterior', 40, 190, 270, { label: 'Back door', lock: 'Back Door' }),
    door('bath', 'door-interior', 580, 470, 90, { label: 'Bathroom door' }),
  ] });
}
const clients = new Set();

const frame = (obj) => `HP1|${Math.floor(Math.random() * 1e6)}|1|1|${JSON.stringify(obj)}`;
function wsSend(sock, text) {
  const b = Buffer.from(text); let h;
  if (b.length < 126) h = Buffer.from([0x81, b.length]);
  else if (b.length < 65536) { h = Buffer.alloc(4); h[0] = 0x81; h[1] = 126; h.writeUInt16BE(b.length, 2); }
  else { h = Buffer.alloc(10); h[0] = 0x81; h[1] = 127; h.writeBigUInt64BE(BigInt(b.length), 2); }
  sock.write(Buffer.concat([h, b]));
}
const mockPanelDefaults = (process.env.FB_MOCK_STYLE || process.env.FB_MOCK_THEME)
  ? { style: process.env.FB_MOCK_STYLE || 'glass', theme: process.env.FB_MOCK_THEME || 'dark' }
  : undefined;
const snapshot = () => ({ v: 1, type: 'snapshot', seq, rooms, lights, fans, locks, covers, switches, scenes, media, thermostats, players, sources, cameras, alarms, sensors: [], weather, floorplanRev: rev, ...(mockPanelDefaults ? { panelDefaults: mockPanelDefaults } : {}), ...(process.env.FB_MOCK_PIN === '1' ? { hostState: { configured: true, adminEnabled: true, isSamplePlan: false, hasActionPin: true } } : {}) });
const broadcast = (o) => { for (const c of clients) wsSend(c, frame(o)); };
function setLight(id, on, level) {
  const l = lights.find((x) => x.id === id); if (!l) return;
  l.on = on; l.level = on ? (level ?? (l.level || 1)) : 0;
  const color = !colorOf.has(id) ? {} : on ? colorOf.get(id) : { kelvin: null, hs: null, effect: '' };
  Object.assign(l, color);
  broadcast({ v: 1, type: 'delta', seq: ++seq, changes: Object.entries({ on: l.on, level: l.level, ...color }).map(([prop, value]) => ({ k: 'light', id, prop, value })) });
  syncMovieNight();
}
// v1.27: "Movie Night" is Living Room Lights at 80 %, so it is active while they are (5 % tolerance, like the host)
const movieNight = scenes.find((s) => s.name === 'Movie Night'), movieLight = lights.find((l) => l.name === 'Living Room Lights');
function syncMovieNight() {
  const active = movieLight.on && Math.abs(movieLight.level - 0.8) <= 0.05; if (active === movieNight.active) return;
  movieNight.active = active; broadcast({ v: 1, type: 'delta', seq: ++seq, changes: [{ k: 'scene', id: movieNight.id, prop: 'active', value: active }] });
}
// light.color (v1.23): exactly one of kelvin, hs, effect; switches the light on, like Home Assistant
function setLightColor(sock, c) {
  const refuse = (message) => wsSend(sock, frame({ v: 1, type: 'error', reqId: c.reqId, message }));
  const l = lights.find((x) => x.id === c.id); if (!l) return refuse('unknown light ' + c.id);
  if (['kelvin', 'hs', 'effect'].filter((k) => c[k] != null).length !== 1) return refuse('light.color needs exactly one of kelvin, hs or effect');
  const cur = colorOf.get(l.id);
  if (c.kelvin != null) { if (!cur || !(c.kelvin >= l.kelvinMin && c.kelvin <= l.kelvinMax)) return refuse('kelvin is not possible'); Object.assign(cur, { kelvin: c.kelvin, hs: null }); }
  else if (c.hs != null) { if (!cur) return refuse('light ' + l.id + ' has no colour'); Object.assign(cur, { kelvin: null, hs: c.hs }); }
  else { if (!l.effects?.includes(c.effect)) return refuse('light ' + l.id + ' does not have effect ' + c.effect); cur.effect = c.effect; }
  setLight(l.id, true);
}
// group.run (v1.22): the rules of the host's GroupActions.cs. FB_MOCK_FAIL=<name> makes that device fail.
function groupRun(sock, c) {
  const refuse = (message) => wsSend(sock, frame({ v: 1, type: 'error', reqId: c.reqId, message }));
  const all = c.scope?.all === true, ids = c.scope?.roomIds;
  if (!all && !(Array.isArray(ids) && ids.length > 0)) return refuse('missing or invalid scope');
  if (c.action === 'lightsOn' && all && c.confirm !== true) return refuse('turning all house lights on requires confirmation');
  const here = (x) => x.online !== false && (all || ids.includes(x.roomId));
  const set = (k, x, props) => { Object.assign(x, props); return Object.entries(props).map(([prop, value]) => ({ k, id: x.id, prop, value })); };
  const seen = new Set(), once = (m) => { const g = m.groupId || 'id' + m.id; return !seen.has(g) && !!seen.add(g); };
  const shades = () => covers.filter((x) => here(x) && !x.guarded);
  const plan = {
    lightsOff: () => ['light', lights.filter((l) => here(l) && l.on), () => ({ on: false, level: 0 })],
    lightsOn: () => ['light', lights.filter((l) => here(l) && !l.on), () => ({ on: true, level: 1 })],
    lightsLevel: () => ['light', lights.filter(here), () => ({ on: c.level > 0, level: c.level })],
    shadesOpen: () => ['cover', shades(), () => ({ state: 'open', position: 100 })],
    shadesClose: () => ['cover', shades(), () => ({ state: 'closed', position: 0 })],
    mediaOff: () => ['media', media.filter((m) => here(m) && m.power === 'on' && once(m)), () => ({ power: 'off' })],
    lockAll: () => ['lock', locks.filter((l) => here(l) && l.state !== 'locked' && l.state !== 'locking'), () => ({ state: 'locked' })],
  }[c.action]?.();
  if (!plan) return refuse('unknown group action ' + c.action);
  const [k, targets, props] = plan, failed = targets.filter((x) => x.name === process.env.FB_MOCK_FAIL).map((x) => ({ k, id: x.id, name: x.name }));
  const changes = targets.filter((x) => !failed.some((f) => f.id === x.id)).flatMap((x) => set(k, x, props(x)));
  if (changes.length > 0) broadcast({ v: 1, type: 'delta', seq: ++seq, changes });
  syncMovieNight();
  wsSend(sock, frame({ v: 1, type: 'groupResult', reqId: c.reqId, total: targets.length, ok: targets.length - failed.length, failed }));
}
const TV_KEYS = ('DPAD_UP DPAD_DOWN DPAD_LEFT DPAD_RIGHT DPAD_CENTER BACK HOME MEDIA_PLAY_PAUSE VOLUME_UP VOLUME_DOWN MUTE POWER MENU INFO CHANNEL_UP CHANNEL_DOWN '
  + 'CAPTIONS MEDIA_REWIND MEDIA_FAST_FORWARD').split(' ');
const frames = new Map();   // HP1 uplink reassembly for long commands (floorplan.save)
function onText(sock, text) {
  const m = /^HP1\|([^|]*)\|(\d+)\|(\d+)\|([\s\S]*)$/.exec(text);
  if (m) {
    const [, id, part, total, body] = m; const k = id + sock.remotePort; const acc = frames.get(k) ?? [];
    acc[Number(part) - 1] = body; frames.set(k, acc);
    if (acc.filter((x) => x !== undefined).length < Number(total)) return;
    frames.delete(k); text = acc.join('');
  }
  let c; try { c = JSON.parse(text); } catch { return; }
  if (c.cmd === 'hello') return wsSend(sock, frame(snapshot()));
  const ch = (k, id, prop, value) => ({ k, id, prop, value });
  if (c.cmd === 'player.browse') {   // top level of a Home Assistant media browser: brand thumbnails on sources, real art on content
    const th = '/api/art/brand';
    const root = c.path === '' ? [['Plex library', 'Albums, artists, playlists', '', 'folder', 'plex-library'], ['Favorites', '', th, 'folder', 'c:fav'], ['Plex', '', th, 'folder', 'c:plex'], ['My media', '', th, 'folder', 'c:mymedia'],
      ['Radio Browser', '', th, 'folder', 'c:radio'], ['UniFi Protect', '', th, 'folder', 'c:unifi'], ['Harbour Songs', 'The Paper Lanterns', '/api/art/plex-1', 'album', 'c:album']] : [];
    const items = root.map(([title, subtitle, artUrl, kind, p]) => ({ title, subtitle, artUrl, kind, path: p }));
    if (c.path === '' && c.player === 'sonos-1') items.unshift(...sources.map((x) => ({ title: x.name, subtitle: 'Line-in', artUrl: '', kind: 'source', icon: x.icon, itemKey: 'source:' + x.id })));
    return wsSend(sock, frame({ v: 1, type: 'browse', reqId: c.reqId, player: c.player, path: c.path, title: c.path === '' ? 'Library' : c.path, items, total: items.length, start: 0 }));
  }
  if (c.cmd === 'player.playSource' || (c.cmd === 'player.play' && String(c.itemKey).startsWith('source:'))) {   // plays the line-in on a Sonos: it then reads as the source
    const src = sources.find((x) => x.id === (c.sourceId ?? String(c.itemKey).slice(7))), p = players.find((x) => x.id === c.player && x.kind === 'ha');
    if (!src || !p) return wsSend(sock, frame({ v: 1, type: 'error', reqId: c.reqId, message: 'unknown source' }));
    Object.assign(p, { state: 'playing', title: src.name, artist: '', album: '', artUrl: '', durationMs: 0, positionMs: 0, canNext: false, canPrev: false, sourceId: src.id, sourceIcon: src.icon });
    return broadcast({ v: 1, type: 'delta', changes: ['state', 'title', 'artist', 'album', 'artUrl', 'durationMs', 'canNext', 'canPrev', 'sourceId', 'sourceIcon'].map((k) => ch('player', p.id, k, p[k])) });
  }
  if (c.cmd === 'scene.recall') {
    const sc = scenes.find((s) => s.id === c.id), refuse = (message) => wsSend(sock, frame({ v: 1, type: 'error', reqId: c.reqId, message }));
    if (!sc) return refuse('unknown scene ' + c.id);
    if (sc.confirm && c.confirm !== true) return refuse('this action requires confirmation');
    if (sc.type === 'button') return;
    if (sc.type === 'script') {
      const run = (on) => { sc.running = on; broadcast({ v: 1, type: 'delta', seq: ++seq, changes: [ch('scene', sc.id, 'running', on)] }); };
      run(true); setTimeout(() => run(false), 4000); return;
    }
  }
  if (c.cmd === 'pin.verify') return wsSend(sock, frame(c.pin === '1234' ? { v: 1, type: 'pinResult', reqId: c.reqId, ok: true } : { v: 1, type: 'error', reqId: c.reqId, message: c.pin ? 'wrong PIN' : 'PIN required' }));   // FB_MOCK_PIN=1
  if (c.cmd === 'alarm.arm' || c.cmd === 'alarm.disarm') {   // any code; a few seconds of exit delay
    const al = alarms.find((x) => x.id === c.id); if (!al) return;
    const to = (state) => { al.state = state; broadcast({ v: 1, type: 'delta', seq: ++seq, changes: [ch('alarm', al.id, 'state', state)] }); };
    if (c.cmd === 'alarm.disarm') return to('disarmed');
    to('arming'); setTimeout(() => { if (al.state === 'arming') to('armed_' + c.mode); }, 5000); return;
  }
  if (c.cmd === 'group.run') return groupRun(sock, c);
  if (c.cmd === 'scene.recall') {
    if (c.id === movieNight.id) setLight(movieLight.id, true, 0.8);
    const used = scenes.find((x) => x.id === c.id); used.lastTriggered = Date.now();
    scenes.forEach((x) => { x.active = x === used; });
    return broadcast({ v: 1, type: 'delta', seq: ++seq, changes: [ch('scene', used.id, 'lastTriggered', used.lastTriggered), ...scenes.map((x) => ch('scene', x.id, 'active', x.active))] });
  }
  if (c.cmd === 'player.transport') { const p = players.find((x) => x.id === c.player) ?? players[0]; p.state = c.action === 'pause' ? 'paused' : c.action === 'playPause' ? (p.state === 'playing' ? 'paused' : 'playing') : c.action === 'stop' ? 'stopped' : 'playing'; broadcast({ v: 1, type: 'delta', changes: [ch('player', p.id, 'state', p.state)] }); return; }
  if (c.cmd === 'player.audio') {   // the checks of the host's HaSpeakerAudio.cs
    const p = players.find((x) => x.id === c.player), s = p?.audio?.find((x) => x.key === c.key);
    const good = s && (s.type === 'bool' ? typeof c.value === 'boolean' : s.type === 'number' ? typeof c.value === 'number' && c.value >= s.min && c.value <= s.max : s.options.includes(c.value));
    if (!good) return wsSend(sock, frame({ v: 1, type: 'error', reqId: c.reqId, message: s ? s.label + ' has an invalid value' : 'sound setting ' + c.key + ' is not available' }));
    s.value = c.value; console.log('[mock] player.audio ' + c.player + ' ' + c.key + ' ' + c.value);
    return broadcast({ v: 1, type: 'delta', changes: [ch('player', p.id, 'audio', p.audio)] });
  }
  if (c.cmd === 'player.tvKey' && !TV_KEYS.includes(c.key)) return wsSend(sock, frame({ v: 1, type: 'error', reqId: c.reqId, message: 'unknown TV key ' + c.key }));
  if (c.cmd === 'media.mute' || c.cmd === 'media.volume' || c.cmd === 'media.volumeStep') {
    const m = media.find((x) => x.id === c.id); if (!m) return;
    if (c.cmd === 'media.volumeStep') return console.log('[mock] media.volumeStep ' + m.name + ' ' + c.dir);
    const prop = c.cmd === 'media.mute' ? 'muted' : 'volume'; m[prop] = c[prop];
    return broadcast({ v: 1, type: 'delta', seq: ++seq, changes: [ch('media', m.id, prop, m[prop])] });
  }
  if (c.cmd === 'player.tvKey' || c.cmd === 'player.tvLaunch') { console.log('[mock] ' + c.cmd + ' ' + c.player + ' ' + (c.key ?? c.app)); return; }
  if (c.cmd === 'media.power') { const m = media.find((x) => x.id === c.id); if (m) { m.power = c.on ? 'on' : 'off'; broadcast({ v: 1, type: 'delta', seq: ++seq, changes: [ch('media', m.id, 'power', m.power)] }); } return; }
  if (String(c.cmd).startsWith('fan.')) {
    const f = fans.find((x) => x.id === c.id); if (!f) return;
    const set = { 'fan.power': { on: c.on }, 'fan.speed': { on: c.percentage > 0, percentage: c.percentage }, 'fan.preset': { presetMode: c.presetMode }, 'fan.oscillate': { oscillating: c.oscillating }, 'fan.direction': { direction: c.direction } }[c.cmd] ?? {};
    Object.assign(f, set);
    return broadcast({ v: 1, type: 'delta', seq: ++seq, changes: Object.entries(set).map(([k, v]) => ch('fan', f.id, k, v)) });
  }
  if (String(c.cmd).startsWith('climate.')) {
    const t = thermostats.find((x) => x.id === c.id); if (!t) return;
    const fail = (message) => wsSend(sock, frame({ v: 1, type: 'error', reqId: c.reqId, message }));
    const list = { 'climate.mode': t.availableModes, 'climate.fanMode': t.fanModes, 'climate.preset': t.presetModes, 'climate.swing': t.swingModes }[c.cmd];
    if (list && !list.includes(c.mode)) return fail(c.mode + ' is not available on thermostat ' + t.id);
    const set = {};
    if (c.cmd === 'climate.setpoint') {
      if (typeof c.value !== 'number' || c.value < t.minTemp || c.value > t.maxTemp) return fail('value must be ' + t.minTemp + '..' + t.maxTemp);
      set[c.which === 'heat' ? 'setpointHeat' : c.which === 'cool' ? 'setpointCool' : 'setpoint'] = c.value;
    } else if (list) set[{ 'climate.mode': 'mode', 'climate.fanMode': 'fanMode', 'climate.preset': 'presetMode', 'climate.swing': 'swingMode' }[c.cmd]] = c.mode;
    else return;
    Object.assign(t, set);
    const heat = t.setpointHeat ?? t.setpoint, cool = t.setpointCool ?? t.setpoint, both = t.mode === 'auto';   // a simple thermostat: runs until the target is reached
    set.action = t.action = t.mode === 'off' ? 'off' : t.mode === 'fan' ? 'fan' : t.mode === 'dry' ? 'drying' : (t.mode === 'heat' || both) && t.currentTemp < heat ? 'heating' : (t.mode === 'cool' || both) && t.currentTemp > cool ? 'cooling' : 'idle';
    return broadcast({ v: 1, type: 'delta', seq: ++seq, changes: Object.entries(set).map(([k, v]) => ch('thermostat', t.id, k, v)) });
  }
  if (c.cmd === 'lock.lock' || c.cmd === 'lock.unlock') {   // like a real lock: a moment of locking/unlocking, then the new state. Env FB_MOCK_LOCK=stuck never gets there (the panel times out).
    const l = locks.find((x) => x.id === c.id), fail = (message) => wsSend(sock, frame({ v: 1, type: 'error', reqId: c.reqId, message }));
    if (!l) return fail('unknown lock ' + c.id);
    const un = c.cmd === 'lock.unlock';
    if (un && !l.canUnlock) return fail('unlocking from the panel is disabled (security.allowUnlock is false)');
    if (un && c.confirm !== true) return fail('unlocking requires confirmation');
    if (un && l.needsPin && c.pin !== '1234') return fail(c.pin ? 'wrong PIN' : 'PIN required');
    const set = (state, by) => { l.state = state; const changes = [ch('lock', l.id, 'state', state)]; if (by) { l.changedBy = by; changes.push(ch('lock', l.id, 'changedBy', by)); } broadcast({ v: 1, type: 'delta', seq: ++seq, changes }); };
    set(un ? 'unlocking' : 'locking');
    if (process.env.FB_MOCK_LOCK !== 'stuck') setTimeout(() => set(un ? 'unlocked' : 'locked', 'Panel'), 1200);
    return;
  }
  if (String(c.cmd).startsWith('cover.')) {   // moves take a moment (opening / closing, then the end position); guarded covers follow the host's rules
    const v = covers.find((x) => x.id === c.id);
    const fail = (message) => wsSend(sock, frame({ v: 1, type: 'error', reqId: c.reqId, message }));
    if (!v) return fail('unknown cover ' + c.id);
    const set = (p) => { Object.assign(v, p); broadcast({ v: 1, type: 'delta', seq: ++seq, changes: Object.entries(p).map(([k, x]) => ch('cover', v.id, k, x)) }); };
    if (c.cmd === 'cover.tilt') return set({ tilt: c.tilt });
    if (c.cmd === 'cover.stop') { clearTimeout(coverTimers.get(v.id)); return set({ state: v.state === 'closed' ? 'closed' : 'open' }); }
    const to = c.cmd === 'cover.open' ? 100 : c.cmd === 'cover.close' ? 0 : c.position;
    const opening = to > (v.position ?? 0) || (v.state === 'closed' && to > 0);
    if (v.guarded && opening && !v.canOpenAccess) return fail('opening garage doors and gates from the panel is disabled (security.allowOpenAccess is false)');
    if (v.guarded && c.confirm !== true) return fail((opening ? 'opening' : 'closing') + ' requires confirmation');
    if (v.guarded && opening && v.needsPin && c.pin !== '1234') return fail(c.pin ? 'wrong PIN' : 'PIN required');   // FB_MOCK_PIN=1
    set({ state: opening ? 'opening' : 'closing' });
    clearTimeout(coverTimers.get(v.id));
    coverTimers.set(v.id, setTimeout(() => set({ position: to, state: to === 0 ? 'closed' : 'open' }), 1200));
    return;
  }
  if (c.cmd === 'switch.on' || c.cmd === 'switch.off') {
    const w = switches.find((x) => x.id === c.id); if (!w) return;
    w.on = c.cmd === 'switch.on';
    return broadcast({ v: 1, type: 'delta', seq: ++seq, changes: [ch('switch', w.id, 'on', w.on)] });
  }
  if (c.cmd === 'light.on') return setLight(c.id, true);
  if (c.cmd === 'light.off') return setLight(c.id, false);
  if (c.cmd === 'light.set') return setLight(c.id, c.level > 0, c.level);
  if (c.cmd === 'light.color') return setLightColor(sock, c);
  if (c.cmd === 'floorplan.get') return wsSend(sock, frame({ v: 1, type: 'floorplan', rev, reqId: c.reqId }));
  if (c.cmd === 'floorplan.save') { planJson = c.json; rev++; broadcast({ v: 1, type: 'floorplan', rev }); }
}
function readFrames(sock, buf) {   // client frames are masked; text frames and close only
  while (buf.length >= 2) {
    let len = buf[1] & 0x7f, off = 2;
    if (len === 126) { len = buf.readUInt16BE(2); off = 4; } else if (len === 127) { len = Number(buf.readBigUInt64BE(2)); off = 10; }
    if (buf.length < off + 4 + len) break;
    const mask = buf.subarray(off, off + 4), data = Buffer.from(buf.subarray(off + 4, off + 4 + len));
    for (let i = 0; i < len; i++) data[i] ^= mask[i % 4];
    const op = buf[0] & 0x0f;
    if (op === 8) { sock.end(); return Buffer.alloc(0); }
    if (op === 1) onText(sock, data.toString());
    buf = buf.subarray(off + 4 + len);
  }
  return buf;
}

// The picture of a camera: an SVG still, and PNG frames in a multipart stream (what MJPEG is, without needing a JPEG encoder). A square walks through the live one.
const camSvg = (c) => `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 640 360"><rect width="640" height="210" fill="#5d7f9c"/><rect y="210" width="640" height="150" fill="#59645a"/><path d="M250 360 L300 210 H340 L390 360z" fill="#8b8f94"/><rect x="60" y="110" width="150" height="130" fill="#a98467"/><path d="M45 115 L135 55 L225 115z" fill="#6b4b3a"/><text x="20" y="34" font-size="22" font-family="Arial" fill="#fff">${c.name}</text></svg>`;
const crc = (buf) => { let c = ~0; for (const b of buf) { c ^= b; for (let k = 0; k < 8; k++) c = (c >>> 1) ^ (c & 1 ? 0xedb88320 : 0); } return ~c >>> 0; };
function chunk(type, data) { const body = Buffer.concat([Buffer.from(type), data]), out = Buffer.alloc(body.length + 8); out.writeUInt32BE(data.length); body.copy(out, 4); out.writeUInt32BE(crc(body), body.length + 4); return out; }
function camPng(n) {
  const w = 320, h = 180, raw = Buffer.alloc((w * 3 + 1) * h), px = (n * 6) % w;
  for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) {
    const house = x > 30 && x < 105 && y > 55 && y < 120, walker = Math.abs(x - px) < 8 && y > 92 && y < 142, path = y > 105 && Math.abs(x - 160) < 10 + (y - 105) * 0.35;
    raw.set(walker ? [240, 196, 77] : house ? [169, 132, 103] : path ? [139, 143, 148] : y < 105 ? [93, 127, 156] : [89, 100, 90], y * (w * 3 + 1) + 1 + x * 3);
  }
  const head = Buffer.alloc(13); head.writeUInt32BE(w); head.writeUInt32BE(h, 4); head.set([8, 2, 0, 0, 0], 8);
  return Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk('IHDR', head), chunk('IDAT', zlib.deflateSync(raw)), chunk('IEND', Buffer.alloc(0))]);
}
function camStream(res) {
  res.writeHead(200, { 'Content-Type': 'multipart/x-mixed-replace; boundary=frame', 'Cache-Control': 'no-store' });
  let n = 0;
  const next = () => { const b = camPng(n++); res.write(`--frame\r\nContent-Type: image/png\r\nContent-Length: ${b.length}\r\n\r\n`); res.write(b); res.write('\r\n'); };
  next(); const t = setInterval(next, 250); res.on('close', () => clearInterval(t));
}

const types = { '.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css', '.svg': 'image/svg+xml', '.json': 'application/json', '.png': 'image/png', '.webmanifest': 'application/manifest+json' };
const send = (res, file) => { res.writeHead(200, { 'Content-Type': types[path.extname(file)] ?? 'application/octet-stream', 'Cache-Control': 'no-store' }); fs.createReadStream(file).pipe(res); };
const server = http.createServer((req, res) => {
  const url = decodeURIComponent(req.url.split('?')[0]);
  const f = /^\/api\/floorplans\/([A-Za-z0-9_-]{1,48})$/.exec(url);
  if (f) {
    if (f[1] === 'floorplan') { res.writeHead(200, { 'Content-Type': 'application/json', 'Cache-Control': 'no-store' }); return res.end(planJson); }
    const file = path.join(fixture, f[1] + '.svg');
    if (fs.existsSync(file)) return send(res, file);
    res.writeHead(404); return res.end();
  }
  const cam = /^\/api\/camera\/(\d+)\/(snapshot|mjpeg)$/.exec(url);
  if (cam) {
    const c = cameras.find((x) => x.id === Number(cam[1]));
    if (!c) { res.writeHead(404); return res.end(); }
    if (cam[2] === 'mjpeg') return camStream(res);
    res.writeHead(200, { 'Content-Type': 'image/svg+xml', 'Cache-Control': 'no-store' }); return res.end(camSvg(c));
  }
  const art = /^\/api\/art\/([A-Za-z0-9_-]+)$/.exec(url);
  if (art && art[1] === 'brand') { res.writeHead(200, { 'Content-Type': 'image/svg+xml', 'Cache-Control': 'no-store' }); return res.end('<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 100 100"><rect width="100" height="100" fill="#fff"/><text x="50" y="72" font-size="70" font-weight="700" text-anchor="middle" fill="#111" font-family="Arial">N</text></svg>'); }
  if (art) {
    const svg = `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 ${art[1] === 'tall' ? '400 600' : '600 600'}"><defs><linearGradient id="g" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#e8a24a"/><stop offset=".55" stop-color="#b8456b"/><stop offset="1" stop-color="#2d2a5c"/></linearGradient></defs><rect width="600" height="600" fill="url(#g)"/><circle cx="300" cy="260" r="130" fill="#fff6d8" opacity=".9"/><path d="M0 400 C150 340 300 460 600 380 V600 H0z" fill="#1b2a4a" opacity=".8"/><path d="M0 470 C200 420 380 520 600 450 V600 H0z" fill="#101a30" opacity=".9"/></svg>`;
    res.writeHead(200, { 'Content-Type': 'image/svg+xml', 'Cache-Control': 'no-store' }); return res.end(svg);
  }
  const dist = path.join(here, '..', 'dist');
  const file = path.join(dist, url.replace(/^[/]+/, '') || 'index.html');
  if (!file.startsWith(dist) || !fs.existsSync(file) || fs.statSync(file).isDirectory()) { res.writeHead(404); return res.end(); }
  send(res, file);
});
server.on('upgrade', (req, sock) => {
  const key = req.headers['sec-websocket-key'];
  sock.write('HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: ' + crypto.createHash('sha1').update(key + '258EAFA5-E914-47DA-95CA-C5AB0DC85B11').digest('base64') + '\r\n\r\n');
  clients.add(sock); let buf = Buffer.alloc(0);
  sock.on('data', (d) => { buf = readFrames(sock, Buffer.concat([buf, d])); });
  sock.on('close', () => clients.delete(sock)); sock.on('error', () => clients.delete(sock));
});
server.listen(port, () => console.log('mock home host on http://localhost:' + port));
