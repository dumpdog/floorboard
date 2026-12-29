import { groupMembers, zonesFor } from './zones';
import type { Alarm, Camera, Change, Cover, Delta, Fan, Kind, Light, Lock, MediaRoom, Player, Room, Scene, SecuritySensor, Snapshot, SourceDef, SwitchEntity, Thermostat, Weather } from './protocol';
import { alarmLook, securityLevel } from './security';

export interface ModelData {
  loaded: boolean;
  seq: number;
  rooms: Room[]; lights: Light[]; fans: Fan[]; locks: Lock[]; covers: Cover[]; switches: SwitchEntity[]; scenes: Scene[]; media: MediaRoom[]; thermostats: Thermostat[]; players: Player[];
  cameras: Camera[]; alarms: Alarm[]; sensors: SecuritySensor[]; weather: Weather[];
  /** Line-in sources (v1.16); absent on older hosts. */
  sources: SourceDef[];
}

export function emptyModel(): ModelData {
  return { loaded: false, seq: 0, rooms: [], lights: [], fans: [], locks: [], covers: [], switches: [], scenes: [], media: [], thermostats: [], players: [], cameras: [], alarms: [], sensors: [], weather: [], sources: [] };
}

export function applySnapshot(m: ModelData, s: Snapshot): void {
  m.rooms = s.rooms ?? []; m.lights = s.lights ?? []; m.scenes = s.scenes ?? []; m.media = s.media ?? []; m.thermostats = s.thermostats ?? []; m.players = s.players ?? [];
  m.cameras = s.cameras ?? []; m.alarms = s.alarms ?? []; m.sensors = s.sensors ?? [];   // absent on hosts older than v1.8
  m.fans = s.fans ?? [];   // absent before v1.17
  m.locks = s.locks ?? [];   // absent before v1.18
  m.covers = s.covers ?? [];   // absent before v1.19
  m.switches = s.switches ?? [];   // absent before v1.25
  m.weather = s.weather ?? [];   // absent before v1.9
  m.sources = s.sources ?? [];   // absent before v1.16
  m.seq = s.seq; m.loaded = true;
}

const tables: Record<Kind, 'rooms' | 'lights' | 'fans' | 'locks' | 'covers' | 'switches' | 'scenes' | 'media' | 'thermostats' | 'players' | 'cameras' | 'alarms' | 'sensors' | 'weather'> = {
  room: 'rooms', light: 'lights', fan: 'fans', lock: 'locks', cover: 'covers', switch: 'switches', scene: 'scenes', media: 'media', thermostat: 'thermostats', player: 'players', camera: 'cameras', alarm: 'alarms', sensor: 'sensors', weather: 'weather',
};

export type DeltaResult = 'ok' | 'stale' | 'gap' | 'unknown' | 'notloaded';

/**
 * Apply one delta. 'stale' = seq already covered by the snapshot (ignored), 'gap' = a message was missed,
 * 'unknown' = a change touched an id we do not have (both mean: ask for hello). Changes before the problem are still applied.
 */
export function applyDelta(m: ModelData, d: Delta): DeltaResult {
  if (!m.loaded) return 'notloaded';
  if (d.seq === undefined) {   // player deltas (STATE-BUS v1.1): no sequence, applied at once
    let bad = false;
    for (const c of d.changes) if (!applyChange(m, c)) bad = true;
    return bad ? 'unknown' : 'ok';
  }
  if (d.seq <= m.seq) return 'stale';
  const gap = d.seq > m.seq + 1;
  let unknown = false;
  for (const c of d.changes) if (!applyChange(m, c)) unknown = true;
  m.seq = d.seq;
  return gap ? 'gap' : unknown ? 'unknown' : 'ok';
}

function applyChange(m: ModelData, c: Change): boolean {
  // Ignore unknown entity kinds from newer hosts instead of triggering snapshot loops (D3).
  if (!Object.prototype.hasOwnProperty.call(tables, c.k)) return true;
  const table = m[tables[c.k as Kind]] as Array<{ id: number | string }> | undefined;
  if (!table) return false;
  const i = table.findIndex((x) => x.id === c.id);
  if (c.prop === '_removed') { if (i >= 0) table.splice(i, 1); return true; }
  if (c.prop === '_added') return i >= 0;
  if (i < 0) return false;
  (table[i] as unknown as Record<string, unknown>)[c.prop] = c.value;
  return true;
}

// ---- derived helpers used by the screens ----

export function roomLights(m: ModelData, roomId: number): Light[] { return m.lights.filter((l) => l.roomId === roomId); }
export function lightsOn(m: ModelData, roomId: number): { on: number; total: number } {
  const ls = roomLights(m, roomId);
  return { on: ls.filter((l) => l.online && l.on).length, total: ls.length };
}
export function roomFans(m: ModelData, roomId: number): Fan[] { return m.fans.filter((f) => f.roomId === roomId); }
export function roomLocks(m: ModelData, roomId: number): Lock[] { return m.locks.filter((l) => l.roomId === roomId); }
export function roomCovers(m: ModelData, roomId: number): Cover[] { return m.covers.filter((c) => c.roomId === roomId); }
export function roomSwitches(m: ModelData, roomId: number): SwitchEntity[] { return m.switches.filter((s) => s.roomId === roomId); }

const sameName = (a: string, b: string): boolean => a.trim().replace(/\s+/g, ' ').toLowerCase() === b.trim().replace(/\s+/g, ' ').toLowerCase();

/** The light that goes with a fan: a floor plan override by name (in `roomName`, else the fan's room, else anywhere), else the light the host linked. */
export function fanLight(m: ModelData, fan: Pick<Fan, 'roomId' | 'lightId'>, lightNameOverride?: string, roomName?: string): Light | undefined {
  if (lightNameOverride) {
    const named = m.lights.filter((l) => sameName(l.name, lightNameOverride));
    const rid = roomName ? m.rooms.find((r) => sameName(r.name, roomName))?.id : undefined;
    const hit = named.find((l) => l.roomId === rid) ?? named.find((l) => l.roomId === fan.roomId) ?? named[0];
    if (hit) return hit;
  }
  return fan.lightId === null || fan.lightId === undefined ? undefined : m.lights.find((l) => l.id === fan.lightId);
}

/** The discrete speeds of a fan (2 to 6). Empty when it has no speed control or a continuous one (then `canSpeed` means: show a slider). */
export function fanSpeedSteps(fan: Pick<Fan, 'canSpeed' | 'percentageStep'>): { label: string; pct: number }[] {
  if (!fan.canSpeed || !(fan.percentageStep >= 15)) return [];
  const count = Math.min(6, Math.max(2, Math.round(100 / fan.percentageStep)));
  if (count === 2) return [{ label: 'Low', pct: 50 }, { label: 'High', pct: 100 }];
  if (count === 3) return [{ label: 'Low', pct: 33 }, { label: 'Med', pct: 67 }, { label: 'High', pct: 100 }];
  return Array.from({ length: count }, (_, i) => ({ label: String(i + 1), pct: Math.round(((i + 1) * 100) / count) }));
}

/** The step closest to the fan's speed; undefined when the fan is off, its speed is unknown (0) or it has no discrete steps. */
export function fanSpeedStep(fan: Fan): { label: string; pct: number } | undefined {
  if (!fan.on || fan.percentage <= 0) return undefined;
  let best: { label: string; pct: number } | undefined;
  for (const s of fanSpeedSteps(fan)) if (!best || Math.abs(s.pct - fan.percentage) < Math.abs(best.pct - fan.percentage)) best = s;
  return best;
}

export function fanStateText(fan: Fan): string {
  if (!fan.online) return 'Offline';
  if (!fan.on) return 'Off';
  if (!fan.canSpeed || fan.percentage <= 0) return 'On';
  return fanSpeedStep(fan)?.label ?? Math.round(fan.percentage) + '%';
}

export function roomMedia(m: ModelData, roomId: number): MediaRoom[] { return m.media.filter((x) => x.roomId === roomId); }
export function roomScenes(m: ModelData, roomId: number): Scene[] { return m.scenes.filter((s) => s.roomId === roomId); }
export function roomThermostats(m: ModelData, roomId: number): Thermostat[] { return m.thermostats.filter((t) => t.roomId === roomId); }

/** "69°F", "21.5°C", "--" when unknown. Whole degrees print without a decimal. */
export function fmtTemp(v: number | null | undefined, units: 'F' | 'C'): string {
  if (v === null || v === undefined || Number.isNaN(v)) return '--';
  return (Math.round(v * 10) / 10).toString() + '°' + units;
}
/** "Heat 69 · Cool 76", "Setpoint 21.5", "" when the thermostat has none. */
export function setpointText(t: Thermostat): string {
  const f = (v: number | null) => (v === null ? '--' : (Math.round(v * 10) / 10).toString());
  if (t.setpointHeat !== null || t.setpointCool !== null) return 'Heat ' + f(t.setpointHeat) + ' · Cool ' + f(t.setpointCool);
  return t.setpoint !== null ? 'Setpoint ' + f(t.setpoint) : '';
}
export const modeLabel = (mode: string): string => (mode === '' ? '' : mode.charAt(0).toUpperCase() + mode.slice(1).replace(/_/g, ' '));
/** What the equipment does right now: "Heating", "Idle", "Off"...; the mode on hosts or thermostats that do not report an action. */
export function climateActionLabel(t: Thermostat): string {
  return t.mode === 'off' ? 'Off' : modeLabel(t.action || t.mode);
}
export type ClimateKind = 'heating' | 'cooling' | 'idle' | 'off';
/** Colour family of a thermostat, from its real action. Without one the mode decides: heat and cool keep their colour. */
export function climateActiveKind(t: Thermostat): ClimateKind {
  if (!t.online || t.mode === 'off') return 'off';
  switch (t.action || t.mode) {
    case 'heating': case 'preheating': case 'defrosting': case 'heat': return 'heating';
    case 'cooling': case 'drying': case 'cool': case 'dry': return 'cooling';
    case 'off': case '': return 'off';
    default: return 'idle';
  }
}
/** "Heating to 21°", "Cooling to 22°", "Idle · 20–24°", "Off". */
export function climateStatus(t: Thermostat): string {
  if (!t.online) return 'Offline';
  const label = climateActionLabel(t) || 'Off', kind = climateActiveKind(t);
  if (kind === 'off') return label;
  const f = (v: number) => (Math.round(v * 10) / 10).toString();
  const heat = t.setpointHeat, cool = t.setpointCool;
  if (t.action && kind !== 'idle') {
    const to = (kind === 'heating' ? heat : cool) ?? t.setpoint;
    return to === null ? label : label + ' to ' + f(to) + '°';
  }
  const at = heat !== null && cool !== null ? f(heat) + '–' + f(cool) : t.setpoint ?? heat ?? cool;
  return at === null ? label : label + ' · ' + (typeof at === 'number' ? f(at) : at) + '°';
}
/** "42%"; "" when unknown (0 is what an unconfigured sensor reports). */
export function fmtHumidity(v: number | null | undefined): string {
  return v === null || v === undefined || !(v > 0) ? '' : Math.round(v) + '%';
}
export interface ClimateExtra { kind: 'fan' | 'preset' | 'swing'; label: string; mode: string; modes: string[] }
/** The optional mode lists this thermostat has (STATE-BUS v1.20); empty when it has none or the host is older. */
export function climateExtras(t: Thermostat): ClimateExtra[] {
  const all: ClimateExtra[] = [
    { kind: 'fan', label: 'Fan', mode: t.fanMode ?? '', modes: t.fanModes ?? [] },
    { kind: 'preset', label: 'Preset', mode: t.presetMode ?? '', modes: t.presetModes ?? [] },
    { kind: 'swing', label: 'Swing', mode: t.swingMode ?? '', modes: t.swingModes ?? [] },
  ];
  return all.filter((x) => x.modes.length > 0);
}
/** The setpoint a +/- press moves, rounded to the step (a press on 69 with step 1 gives 70). Clamped to the thermostat's own limits when known. */
export function stepSetpoint(current: number | null, dir: 1 | -1, step: number, units: 'F' | 'C', minTemp?: number | null, maxTemp?: number | null): number {
  const min = minTemp ?? (units === 'F' ? 40 : 4), max = maxTemp ?? (units === 'F' ? 100 : 38);
  const base = current ?? (units === 'F' ? 70 : 21);
  const next = Math.round((base + dir * step) / step) * step;
  return Math.min(max, Math.max(min, Math.round(next * 100) / 100));
}

export function sourceName(x: MediaRoom): string { return x.sources.find((s) => s.id === x.sourceId)?.name ?? ''; }

/** One line for a room tile: "Off", "Radio 22%", "Muted"; empty when the room has no media. */
export function mediaStatus(m: ModelData, roomId: number): string {
  const rooms = roomMedia(m, roomId);
  if (rooms.length === 0) return '';
  const on = rooms.find((r) => r.power === 'on');
  if (!on) return 'Media off';
  const src = sourceName(on);
  const vol = on.volumeControl === 'none' ? '' : on.muted ? 'muted' : Math.round(on.volume * 100) + '%';
  return [src || 'On', vol].filter(Boolean).join(' · ');
}

/** Progress interpolation per STATE-BUS: positionMs + (now - positionAt) while playing, clamped to the duration. */
export function interpolatePosition(p: Player, nowMs: number): number {
  let pos = p.positionMs;
  if (p.state === 'playing') pos += Math.max(0, nowMs - p.positionAt);
  if (p.durationMs > 0) pos = Math.min(pos, p.durationMs);
  return Math.max(0, pos);
}

export function formatTime(ms: number): string {
  const s = Math.max(0, Math.floor(ms / 1000));
  const m = Math.floor(s / 60);
  return m + ':' + String(s % 60).padStart(2, '0');
}

/** The player that is this media room: its own (Home Assistant, v1.14), else the one behind the selected source. "" = none. */
export const linkedPlayerId = (r: MediaRoom): string => r.playerId || r.sources.find((s) => s.id === r.sourceId)?.playerId || '';

/**
 * The device a room with several (TV, speaker, turntable) opens on: one whose player is playing (but not a speaker that only carries the sound of a TV
 * that is on), else one that is switched on (a TV first), else one whose player is paused, else the first.
 */
export function preferredMedia(m: ModelData, roomId: number): number | null {
  const rooms = roomMedia(m, roomId);
  const playerState = (r: MediaRoom) => { const id = linkedPlayerId(r); return id ? m.players.find((p) => p.id === id && p.online)?.state : undefined; };
  const tvOn = rooms.some((r) => r.deviceClass === 'tv' && r.power === 'on');
  const carriesTv = (r: MediaRoom) => tvOn && r.deviceClass !== 'tv' && sourceName(r).toLowerCase() === 'tv';
  const on = rooms.filter((r) => r.power === 'on' && r.canPower !== false);
  const pick = rooms.find((r) => playerState(r) === 'playing' && !carriesTv(r))
    ?? on.find((r) => r.deviceClass === 'tv') ?? on[0]
    ?? rooms.find((r) => playerState(r) === 'paused')
    ?? rooms[0];
  return pick?.id ?? null;
}

// ---- Watch / Listen rooms (a TV and a speaker in one room) ----

const playerOf = (m: ModelData, r: MediaRoom): Player | undefined => { const id = linkedPlayerId(r); return id ? m.players.find((p) => p.id === id && p.online) : undefined; };

/** A room with both a TV and something that is not a TV (speaker, turntable): the one place the Watch / Listen chooser applies. */
export function isAvRoom(m: ModelData, roomId: number): boolean {
  const rooms = roomMedia(m, roomId);
  return rooms.some((r) => r.deviceClass === 'tv') && rooms.some((r) => r.deviceClass !== 'tv');
}

/** The player has something rich to show: it plays, or is paused with media, and is not a screensaver. */
export function playerHasMedia(p: Player | undefined): boolean {
  return !!p && p.online && !p.tvIdle && (p.state === 'playing' || (p.state === 'paused' && !!(p.title || p.appName)));
}

/**
 * Is this media device in use right now: its player plays (or is paused on media), or a TV is on and not on a screensaver / the launcher, or a device
 * with no player to tell is switched on. A speaker that is on but whose player is stopped is not.
 */
export function mediaInUse(m: ModelData, r: MediaRoom): boolean {
  const p = playerOf(m, r);
  if (playerHasMedia(p)) return true;
  if (r.canPower === false || r.power !== 'on') return false;
  if (r.deviceClass === 'tv') return !p?.tvIdle;
  return !p;
}

/** Is anything playing or in use in this room. */
export function roomInUse(m: ModelData, roomId: number): boolean { return roomMedia(m, roomId).some((r) => mediaInUse(m, r)); }

/** Show the Watch / Listen buttons instead of a media card: an audio+video room, nothing in use, and no device picked yet. */
export function showAvChooser(m: ModelData, roomId: number, picked: number | null): boolean {
  return picked === null && isAvRoom(m, roomId) && !roomInUse(m, roomId);
}

/** The TV and the speaker the two buttons lead to. */
export function avChoices(m: ModelData, roomId: number): { watch: MediaRoom | undefined; listen: MediaRoom | undefined } {
  const rooms = roomMedia(m, roomId);
  return { watch: rooms.find((r) => r.deviceClass === 'tv'), listen: rooms.find((r) => r.deviceClass !== 'tv' && r.canPower !== false && r.power === 'on') ?? rooms.find((r) => r.deviceClass !== 'tv') };
}

/** The TV remote opens by itself while nothing rich plays on the TV (idle, an app menu); a toggle overrides it. */
export function tvRemoteAuto(p: Player | undefined): boolean { return !!p?.hasRemote && !playerHasMedia(p); }

/**
 * What a room is playing, for a room card: the linked player's title and artist (or TV app), else the source name. A media room is linked to a player
 * by its own playerId (Home Assistant, v1.14) or through the selected source. With several devices, one whose player is playing wins, then a TV that is on,
 * then any that is on. null when everything is off, idle without a source, or the room has no media.
 */
export function roomNowPlaying(m: ModelData, roomId: number): { room: string; title: string; subtitle: string; artUrl: string | null } | null {
  const rows = roomMedia(m, roomId).map((r) => {
    const src = r.sources.find((s) => s.id === r.sourceId);
    const id = linkedPlayerId(r);
    const pl = id ? m.players.find((p) => p.id === id) : undefined;
    return { r, src, pl: pl && pl.online && !pl.tvIdle && pl.state !== 'stopped' && (pl.title || pl.appName) ? pl : undefined };
  });
  // an always-on speaker (canPower false) may be playing while its power says off
  const live = rows.filter((x) => x.r.power === 'on' || (x.r.canPower === false && x.pl?.state === 'playing'));
  const rank = (x: (typeof rows)[number]) => (x.pl?.state === 'playing' ? 3 : x.r.deviceClass === 'tv' ? 2 : x.pl ? 1 : 0);
  for (const { r, src, pl } of live.sort((a, b) => rank(b) - rank(a))) {
    if (pl) return { room: r.name, title: pl.title || pl.appName!, subtitle: pl.artist || (pl.title && pl.appName) || src?.name || r.name, artUrl: pl.artUrl };
    if (src) return { room: r.name, title: src.name, subtitle: r.name, artUrl: null };
  }
  return null;
}

/** Ids of the lights that are on in a room (what "all off" switches off). */
export function lightsOnIds(m: ModelData, roomId: number): number[] { return roomLights(m, roomId).filter((l) => l.online && l.on).map((l) => l.id); }

/**
 * What the power-off button on a now-playing card switches off: the rooms that are on and play this player (a TV or amp with power control, or the
 * source based zones of a multi-room system); else, for an always-on speaker carrying TV audio, the TV of its room; else the player itself, stopped
 * (an always-on speaker playing music or a line-in, or a standalone player). Nothing to switch off gives no rooms and stopPlayer false.
 */
export function playerPowerOff(m: ModelData, p: Player): { rooms: number[]; stopPlayer: boolean } {
  const direct = new Set<number>();
  for (const r of m.media) if (r.playerId === p.id && r.canPower !== false && r.power === 'on') direct.add(r.id);
  for (const z of groupMembers(zonesFor(m.media, p.id), p.id)) if (!z.peer && z.m.canPower !== false && z.m.power === 'on') direct.add(z.m.id);
  if (direct.size > 0) return { rooms: [...direct], stopPlayer: false };
  const own = m.media.find((r) => r.playerId === p.id);
  if (own && own.canPower === false && (sourceName(own).toLowerCase() === 'tv' || !!(p.appId?.trim() || p.appName?.trim()))) {
    const tvs = m.media.filter((r) => r.roomId === own.roomId && r.deviceClass === 'tv' && r.canPower !== false && r.power === 'on');
    if (tvs.length > 0) return { rooms: tvs.map((t) => t.id), stopPlayer: false };
  }
  if (p.online && p.state !== 'stopped') return { rooms: [], stopPlayer: true };
  return { rooms: [], stopPlayer: false };
}

/** The player to show when nothing else says which: one that is playing, else a paused one, else any online player. */
export function activePlayer(players: Player[]): Player | undefined {
  return players.find((p) => p.online && p.state === 'playing') ?? players.find((p) => p.online && p.state === 'paused') ?? players.find((p) => p.online);
}

/** What is playing now: every player that plays (one entry per group playing the same thing), else the first paused one. */
export function activePlayers(players: Player[]): Player[] {
  const playing = players.filter((p) => p.online && p.state === 'playing');
  if (playing.length === 0) { const p = players.find((x) => x.online && x.state === 'paused'); return p ? [p] : []; }
  const seen = new Set<string>();
  return playing.filter((p) => { const k = p.title && p.artist ? [p.title, p.artist, p.album].join('|') : p.id; if (seen.has(k)) return false; seen.add(k); return true; });
}

/** The room Home shows under the media: the one last controlled from this device, else the one with the most lights on, else the first with lights. The host's "Unassigned" room (devices without an area) only when it was really used. */
export function focusRoom(m: ModelData, last: number | null): number | null {
  if (last !== null && m.rooms.some((r) => r.id === last) && (roomLights(m, last).length > 0 || roomFans(m, last).length > 0 || roomThermostats(m, last).length > 0 || roomScenes(m, last).length > 0)) return last;
  let best: number | null = null, on = -1;
  for (const r of m.rooms) { const l = lightsOn(m, r.id); if (r.name !== 'Unassigned' && l.total > 0 && l.on > on) { best = r.id; on = l.on; } }
  return best;
}

/** Accessible name of the Security navigation button: the alarm state is never shown by the dot alone. */
export function alarmNavLabel(alarms: Pick<Alarm, 'state' | 'online'>[]): string {
  const level = securityLevel(alarms);
  if (level === 'none') return 'Security';
  if (level === 'triggered') return 'Security, triggered';
  const looks = alarms.filter((a) => a.online).map((a) => alarmLook(a.state));
  const look = looks.find((l) => (level === 'armed' ? l.armed : l.busy));
  return 'Security, ' + (look?.label.toLowerCase() ?? level);
}
