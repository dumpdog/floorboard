// Pure helpers of the admin page (no DOM, no network) so they can be unit tested.
import { isOpeningSensor, matchSensor, opensSensor, TYPE_LABEL, MIN_LENGTH, MAX_LENGTH } from '../lib/floorplan/openings';
import { DEFAULT_STYLE, DEFAULT_THEME, parseColorTheme, parseStyle, type ColorTheme, type StyleTheme } from '../lib/style';
import type { Opening } from '../lib/floorplan/types';
import type { SecuritySensor } from '../lib/protocol';

/** Resolve the admin page's style and color mode from a session or config `panel` object, falling back to defaults. */
export function resolveAdminTheme(panel?: { style?: unknown; theme?: unknown } | null): { style: StyleTheme; theme: ColorTheme } {
  return {
    style: parseStyle(panel?.style) ?? DEFAULT_STYLE,
    theme: parseColorTheme(panel?.theme) ?? DEFAULT_THEME,
  };
}

/** Same rule as the host (GlobRules.IsValid): an entity id pattern like light.kitchen_* . */
const PATTERN = /^[A-Za-z0-9_.*-]{1,120}$/;
export function isValidPattern(p: string): boolean { const t = p.trim(); return PATTERN.test(t) && t.includes('.'); }

/** Entity id glob (case-insensitive, * wildcard), the same semantics as ha.exclude on the host. */
export function globToRegExp(p: string): RegExp {
  return new RegExp('^' + p.trim().replace(/[.+?^${}()|[\]\\]/g, '\\$&').replace(/\*/g, '.*') + '$', 'i');
}
/** Compile an exclude list once; the returned test is then run per entity. */
export function compileMatcher(patterns: string[]): (id: string) => boolean {
  const rx = patterns.filter(p => p.trim()).map(globToRegExp);
  return id => rx.some(r => r.test(id));
}
export function matchesAny(patterns: string[], id: string): boolean { return compileMatcher(patterns)(id); }

/** The textarea of exclude rules: one per line (commas also split), blanks and duplicates dropped, bad ones reported. */
export function parsePatterns(text: string): { patterns: string[]; errors: string[] } {
  const patterns: string[] = [], errors: string[] = [], seen = new Set<string>();
  for (const raw of text.split(/[\n,]/)) {
    const p = raw.trim(); if (!p) continue;
    if (!isValidPattern(p)) { errors.push(`'${p.length > 40 ? p.slice(0, 40) + '...' : p}' is not an entity id pattern (like light.kitchen_*)`); continue; }
    const k = p.toLowerCase(); if (seen.has(k)) continue; seen.add(k); patterns.push(p);
  }
  return { patterns, errors };
}

export interface EntityRow { entityId: string; name: string; domain: string; area: string; disabled?: boolean; hidden?: boolean; }

/** The domains Floorboard turns into something on the panel (anything else is never shown, so excluding it is pointless). */
export const MAPPED_DOMAINS = ['light', 'switch', 'input_boolean', 'fan', 'lock', 'cover', 'scene', 'script', 'button', 'input_button', 'media_player', 'climate', 'camera', 'alarm_control_panel', 'binary_sensor'];

/** Scripts and buttons the owner can put on the panel as quick actions: not disabled, hidden or excluded, and not a config or diagnostic entity (the host never shows those). */
export function actionCandidates<T extends EntityRow & { category?: string; excluded?: boolean }>(entities: T[]): T[] {
  return entities.filter(e => ['script', 'button', 'input_button'].includes(e.domain) && !e.disabled && !e.hidden && !e.excluded && !e.category)
    .sort((a, b) => (a.name || a.entityId).localeCompare(b.name || b.entityId));
}
/** How a pattern list covers an entity: named itself, only through a wildcard (cannot be unticked on its own), or not at all. */
export function patternCover(patterns: string[], entityId: string): 'exact' | 'wildcard' | '' {
  if (patterns.some(p => p.trim().toLowerCase() === entityId.toLowerCase())) return matchesAny(patterns.filter(p => p.trim().toLowerCase() !== entityId.toLowerCase()), entityId) ? 'wildcard' : 'exact';
  return matchesAny(patterns, entityId) ? 'wildcard' : '';
}


// ---- switches: ha.switches (shown as switches) and ha.lightSwitches (shown as lights) ----

/** Switches and helpers the owner can put on the panel: not disabled, hidden or excluded, and not a config or diagnostic entity (LED and "do not disturb" toggles of other devices). */
export function switchCandidates<T extends EntityRow & { category?: string; excluded?: boolean }>(entities: T[]): T[] {
  return entities.filter(e => ['switch', 'input_boolean'].includes(e.domain) && !e.disabled && !e.hidden && !e.excluded && !e.category)
    .sort((a, b) => (a.name || a.entityId).localeCompare(b.name || b.entityId));
}

const COLD = /fridge|refrigerat|freezer/;
const NETWORK = /camera|webcam|doorcam|router|modem|network|ethernet|firewall|unifi|server/;
/** Short words only count on their own ("ups" is not in "cups" or "upstairs"); a number may follow ("cam2"). */
const NETWORK_WORD = /(^|[^a-z])(cam|switch|ups|nas|nvr|poe|hub|bridge|gateway)s?(?![a-z])/;
/** Why turning this switch off could hurt, judged by its entity id and name; '' when nothing looks risky. A guess, so it warns and never blocks. */
export function switchWarning(entityId: string, name: string): string {
  const objectId = entityId.slice(entityId.indexOf('.') + 1);   // the domain itself says "switch"
  const texts = [objectId, name || ''].map(t => t.toLowerCase());
  if (texts.some(t => NETWORK.test(t) || NETWORK_WORD.test(t))) return 'May power network or camera gear';
  return texts.some(t => COLD.test(t)) ? 'May power a fridge or freezer' : '';
}
export function isRiskySwitch(entityId: string, name: string): boolean { return switchWarning(entityId, name) !== ''; }

const sameId = (a: string, b: string) => a.trim().toLowerCase() === b.trim().toLowerCase();
/** The host's rule when ha.lightSwitches is not set (HaSource.IsLightSwitch): "light" or "bulb" in the id or name, but no LEDs, motion or camera switches. */
export function isLightByName(entityId: string, name: string): boolean {
  const id = entityId.toLowerCase(), n = (name || '').toLowerCase();
  if (id.endsWith('_led') || n.endsWith(' led')) return false;
  if ([id, n].some(t => t.includes('motion') || t.includes('cam'))) return false;
  return [id, n].some(t => t.includes('light') || t.includes('bulb'));
}
/** Is this switch shown as a light? `list` is ha.lightSwitches: exact entity ids (no wildcards), or null for the name rule. Only switch.* can be a light. */
export function treatedAsLight(list: string[] | null, e: { entityId: string; name: string }): boolean {
  if (!e.entityId.toLowerCase().startsWith('switch.')) return false;
  return list ? list.some(x => sameId(x, e.entityId)) : isLightByName(e.entityId, e.name);
}
/** Add or remove one exact entity id. */
export function toggleListed(list: string[], entityId: string, on: boolean): string[] {
  const rest = list.filter(x => !sameId(x, entityId));
  return on ? [...rest, entityId] : rest;
}
/** Turn the owner's own light list on (starting from what the name rule picks, so nothing changes until they edit it) or off (null = name rule). */
export function setLightOverride(on: boolean, candidates: { entityId: string; name: string }[]): string[] | null {
  return on ? candidates.filter(e => treatedAsLight(null, e)).map(e => e.entityId) : null;
}

// ---- links into Home Assistant ----

/** The Home Assistant address as a link base, or null when it is not a plain http(s) address (never javascript: and the like). */
function haBase(haUrl: string | null | undefined): string | null {
  const u = (haUrl ?? '').trim(); return validateUrl(u) === null ? u.replace(/\/+$/, '') : null;
}
/** Home Assistant's entity settings list, searched for one entity (rename it or set its area there). */
export function haEntitySettingsUrl(haUrl: string | null | undefined, entityId: string | null | undefined): string | null {
  const base = haBase(haUrl), id = (entityId ?? '').trim();
  return base && id ? `${base}/config/entities?search=${encodeURIComponent(id)}` : null;
}
/** Home Assistant's areas page. */
export function haAreasUrl(haUrl: string | null | undefined): string | null { const base = haBase(haUrl); return base && base + '/config/areas/dashboard'; }

// ---- backups ----

export interface Backup { id: string; name: string; size: number; modifiedUtc: string; }
export const isFloorplanBackup = (b: Pick<Backup, 'id'>): boolean => b.id === 'floorplan.json' || b.id.startsWith('floorplans/');
/** What a backup holds, in words. */
export function backupKind(b: Pick<Backup, 'id'>): string {
  return b.id === 'config.json' ? 'Settings' : b.id === 'players.json' ? 'Speakers' : b.id === 'floorplan.json' ? 'Floor plan' : 'Floor drawing';
}
/** "Settings  -  1.2 KB  -  version of 5/1/2026, 12:00:00 PM" */
export function backupDetail(b: Backup, formatDate: (d: Date) => string = d => d.toLocaleString()): string {
  const d = new Date(b.modifiedUtc);
  return [backupKind(b), formatBytes(b.size), Number.isNaN(d.getTime()) ? '' : 'version of ' + formatDate(d)].filter(Boolean).join('  -  ');
}
export function restoreQuestion(name: string): string { return `Restore ${name} from its previous backup? The current file will become the new backup so you can undo.`; }

/** Live preview of an exclude list: what the draft patterns would hide. */
export function previewExcludes<T extends EntityRow>(entities: T[], patterns: string[], domain = ''): { excluded: T[]; kept: T[] } {
  const isExcluded = compileMatcher(patterns);
  const excluded: T[] = [], kept: T[] = [];
  for (const e of entities) {
    if (domain && e.domain !== domain) continue;
    if (e.disabled) continue;
    (isExcluded(e.entityId) ? excluded : kept).push(e);
  }
  return { excluded, kept };
}

/** null when fine, else the message. Mirrors ConfigEditor.CheckUrl on the host. */
export function validateUrl(u: string): string | null {
  const s = u.trim();
  if (!s) return 'is required';
  let x: URL; try { x = new URL(s); } catch { return 'must be a full http:// or https:// address'; }
  if (x.protocol !== 'http:' && x.protocol !== 'https:') return 'must be a full http:// or https:// address';
  if (x.username || x.password) return 'must not contain a user name or password';
  if (x.search || x.hash) return 'must not have a query or fragment';
  return null;
}

export const MIN_PASSWORD = 8;
export function validatePassword(pw: string, confirm?: string): string | null {
  if (pw.length < MIN_PASSWORD) return `The password must be at least ${MIN_PASSWORD} characters.`;
  if (pw.length > 200) return 'The password is too long.';
  if (confirm !== undefined && pw !== confirm) return 'The two passwords differ.';
  return null;
}

export interface PlayerTvConfig {
  appEntities?: string[];
  mediaEntities?: string[];
  sources?: string[];
  when?: 'tv' | 'always';
  /** App shortcuts of the TV remote; edited in players.json, kept as they are here. */
  apps?: { name: string; app: string }[];
}
export type Player = { id: string; name?: string; kind?: string; tv?: PlayerTvConfig; [k: string]: unknown };

export function slugId(base: string, taken: Iterable<string>): string {
  const used = new Set([...taken].map(x => x.toLowerCase()));
  let id = base.replace(/^media_player\./, '').replace(/[^A-Za-z0-9_-]/g, '-').replace(/^[^A-Za-z0-9]+/, '').slice(0, 36) || 'player';
  const root = id; for (let n = 2; used.has(id.toLowerCase()); n++) id = `${root}-${n}`;
  return id;
}

export function addHaPlayer(players: Player[], d: { entityId: string; name: string }): Player[] {
  if (players.some(p => p.entityId === d.entityId)) return players;
  return [...players, { id: slugId(d.entityId, players.map(p => p.id)), name: d.name || d.entityId, kind: 'ha', entityId: d.entityId }];
}

export function addPlexamp(players: Player[], f: { name: string; url: string; plexUrl?: string; library?: string }): Player[] {
  const p: Player = { id: slugId('plexamp', players.map(x => x.id)), name: f.name || 'Plexamp', kind: 'plexamp', url: f.url.trim().replace(/\/+$/, ''), tokenRef: 'plex' };
  if (f.plexUrl && f.plexUrl.trim()) p.plexUrl = f.plexUrl.trim().replace(/\/+$/, '');
  if (f.library && f.library.trim()) p.library = f.library.trim();
  return [...players, p];
}

/** A Sonos Port (or other Sonos with a line-in) can be a source instead of a player: kind "sonosLineIn" with an icon. Turning it off gives the Home Assistant player back. */
export function isLineInSource(p: Player): boolean { return p.kind === 'sonosLineIn'; }
export function setPlayerSource(p: Player, on: boolean, icon = 'turntable'): Player {
  if (on) { if (isLineInSource(p) || p.kind !== 'ha') return p; const { tv: _tv, libraryPlayer: _lp, plexServerId: _ps, ...rest } = p; return { ...rest, kind: 'sonosLineIn', icon }; }
  if (!isLineInSource(p)) return p;
  const { icon: _icon, ...rest } = p; return { ...rest, kind: 'ha' };
}

export function movePlayer(players: Player[], i: number, dir: -1 | 1): Player[] {
  const j = i + dir; if (i < 0 || j < 0 || i >= players.length || j >= players.length) return players;
  const a = players.slice(); [a[i], a[j]] = [a[j], a[i]]; return a;
}
export function removePlayer(players: Player[], i: number): Player[] { return players.filter((_, k) => k !== i); }

/** Parse a comma- or newline-separated list (entity ids, wildcards, or source names), trimming blanks and deduping case-insensitively. */
export function parseTvEntities(text: string): string[] {
  const out: string[] = [], seen = new Set<string>();
  for (const raw of text.split(/[\n,]/)) {
    const t = raw.trim(); if (!t) continue;
    const k = t.toLowerCase(); if (seen.has(k)) continue;
    seen.add(k); out.push(t);
  }
  return out;
}

/** True when a Home Assistant speaker has at least one linked TV/Shield or Plex/Jellyfin entity. */
export function hasPlayerTv(p: Player): boolean {
  return (p.tv?.appEntities?.length ?? 0) > 0 || (p.tv?.mediaEntities?.length ?? 0) > 0;
}

/** Update a speaker's optional `tv` block from text or string arrays; omits `tv` cleanly when both entity lists are empty. */
export function setPlayerTv(
  p: Player,
  draft: { appEntities?: string | string[]; mediaEntities?: string | string[]; sources?: string | string[]; when?: 'tv' | 'always' },
): Player {
  const norm = (v?: string | string[]) => (Array.isArray(v) ? parseTvEntities(v.join('\n')) : parseTvEntities(v ?? ''));
  const appEntities = norm(draft.appEntities);
  const mediaEntities = norm(draft.mediaEntities);
  const sources = norm(draft.sources);
  const when = draft.when ?? p.tv?.when;
  const next: Player = { ...p };
  if (appEntities.length === 0 && mediaEntities.length === 0) {
    delete next.tv;
    return next;
  }
  const tv: PlayerTvConfig = {};
  if (appEntities.length > 0) tv.appEntities = appEntities;
  if (mediaEntities.length > 0) tv.mediaEntities = mediaEntities;
  if (sources.length > 0) tv.sources = sources;
  if (when === 'tv' || when === 'always') tv.when = when;
  if (p.tv?.apps) tv.apps = p.tv.apps;
  next.tv = tv;
  return next;
}

/** Client-side checks before a save (the host repeats them): unique ids, names, urls, tv entity patterns. */
export function playerProblems(players: Player[]): string[] {
  const out: string[] = [], ids = new Set<string>();
  players.forEach((p, i) => {
    const at = `Speaker ${i + 1}`;
    if (!/^[A-Za-z0-9][A-Za-z0-9_-]{0,39}$/.test(p.id || '')) out.push(`${at}: the id must be 1-40 letters, digits, - or _`);
    else if (ids.has(p.id.toLowerCase())) out.push(`${at}: the id '${p.id}' is used twice`); else ids.add(p.id.toLowerCase());
    if ((p.kind || 'plexamp') === 'plexamp') { const e = validateUrl(String(p.url || '')); if (e) out.push(`${at}: url ${e}`); }
    if (p.tv) {
      for (const e of [...(p.tv.appEntities ?? []), ...(p.tv.mediaEntities ?? [])]) {
        if (!isValidPattern(e)) out.push(`${at}: '${e}' is not an entity id pattern (like media_player.living_room_shield)`);
      }
    }
  });
  return out;
}

/** Turn JSON.parse's message into a line and column for the floor plan editor. null when the text parses. */
export function jsonProblem(text: string): { message: string; line: number; col: number } | null {
  try { JSON.parse(text); return null; } catch (e) {
    const msg = String((e as Error).message);
    const m = /position (\d+)/.exec(msg) || /line (\d+) column (\d+)/.exec(msg);
    let line = 1, col = 1;
    if (m && m.length === 3) { line = Number(m[1]); col = Number(m[2]); }
    else if (m) { const pos = Math.min(Number(m[1]), text.length); const before = text.slice(0, pos); line = before.split('\n').length; col = pos - before.lastIndexOf('\n'); }
    return { message: msg, line, col };
  }
}

export function safeSvgName(fileName: string): string {
  const base = fileName.replace(/\.svg$/i, '').replace(/[^A-Za-z0-9_-]/g, '-').replace(/^[^A-Za-z0-9]+/, '').slice(0, 40);
  return base ? base + '.svg' : '';
}

export function formatBytes(n: number): string { return n < 1024 ? `${n} B` : n < 1048576 ? `${(n / 1024).toFixed(1)} KB` : `${(n / 1048576).toFixed(1)} MB`; }

export function formatUptime(s: number): string {
  const d = Math.floor(s / 86400), h = Math.floor(s % 86400 / 3600), m = Math.floor(s % 3600 / 60);
  return d > 0 ? `${d}d ${h}h` : h > 0 ? `${h}h ${m}m` : m > 0 ? `${m}m ${Math.floor(s % 60)}s` : `${Math.floor(s)}s`;
}

/** ok / warn / bad for the source health line the host prints ("HA UP, http://...", "HA DOWN (...)", "EMPTY (...)"). */
export function healthLevel(h: string): 'ok' | 'warn' | 'bad' {
  const t = (h || '').toUpperCase();
  if (/\bDOWN\b|\bEMPTY\b|ERR/.test(t)) return 'bad';
  if (/\bUP\b|\bOK\b|CONNECTED/.test(t)) return 'ok';
  return 'warn';
}

// ---- floors of floorplan.json (the Floors card of the Floor plan tab; same document shape as docs/FLOORPLAN.md) ----

export type PlanDoc = { version?: number; floors?: PlanFloor[]; rooms?: { floorId?: string; [k: string]: unknown }[]; devices?: { floorId?: string; [k: string]: unknown }[]; openings?: Opening[]; [k: string]: unknown };
export type PlanFloor = { id: string; name?: string; svg: string; viewBox?: string; level?: number; short?: string; [k: string]: unknown };

/** The viewBox of an SVG text ("0 0 1000 640"): its viewBox attribute, else "0 0 width height" from numeric width and height. null when neither is usable. */
export function svgViewBox(svg: string): string | null {
  const root = /<svg\b[^>]*>/i.exec(svg)?.[0]; if (!root) return null;
  const attr = (n: string) => new RegExp(`\\s${n}\\s*=\\s*("([^"]*)"|'([^']*)')`, 'i').exec(root);
  const vb = attr('viewBox'), v = vb && (vb[2] ?? vb[3]);
  if (v) {
    const n = v.trim().split(/[\s,]+/).map(Number);
    if (n.length === 4 && n.every(Number.isFinite) && n[2] > 0 && n[3] > 0) return n.map(x => Math.round(x * 100) / 100).join(' ');
  }
  const num = (n: string) => { const m = attr(n), s = m && (m[2] ?? m[3]); return s && /^\s*[\d.]+(px)?\s*$/.test(s) ? parseFloat(s) : NaN; };
  const w = num('width'), h = num('height');
  return w > 0 && h > 0 ? `0 0 ${Math.round(w * 100) / 100} ${Math.round(h * 100) / 100}` : null;
}

/** Whole number from a text field, '' = none (undefined), anything else = null (invalid). The host accepts -9 to 99. */
export function parseLevel(text: string): number | undefined | null {
  const t = text.trim(); if (t === '') return undefined;
  if (!/^-?\d+$/.test(t)) return null;
  const n = Number(t); return n >= -9 && n <= 99 ? n : null;
}

/** A floor id from its name ("Upstairs" -> "upstairs"), unique among `taken`. */
export function floorId(name: string, taken: Iterable<string>): string {
  const used = new Set([...taken].map(x => x.toLowerCase()));
  const root = name.toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-+|-+$/g, '').slice(0, 30) || 'floor';
  let id = root; for (let n = 2; used.has(id); n++) id = `${root}-${n}`;
  return id;
}

/** Add a floor (rooms and devices come later, from the panel's edit mode). `svg` is the stored file name like "upstairs.svg". */
export function addFloor(doc: PlanDoc, f: { id: string; name: string; svg: string; viewBox: string; level?: number; short?: string }): PlanDoc {
  const fl: PlanFloor = { id: f.id, name: f.name, svg: 'floorplans/' + f.svg.replace(/^floorplans\//, ''), viewBox: f.viewBox };
  if (f.level !== undefined) fl.level = f.level;
  if (f.short) fl.short = f.short.trim().slice(0, 3);
  return { ...doc, floors: [...(doc.floors ?? []), fl] };
}

/** Change name, level and short label of a floor; an empty level or short removes the field. */
export function updateFloor(doc: PlanDoc, id: string, p: { name?: string; level?: number | undefined; short?: string }): PlanDoc {
  return {
    ...doc, floors: (doc.floors ?? []).map(f => {
      if (f.id !== id) return f;
      const n: PlanFloor = { ...f };
      if (p.name !== undefined && p.name.trim()) n.name = p.name.trim();
      if ('level' in p) { if (p.level === undefined) delete n.level; else n.level = p.level; }
      if (p.short !== undefined) { const s = p.short.trim().slice(0, 3); if (s) n.short = s; else delete n.short; }
      return n;
    }),
  };
}

/** Delete a floor with its rooms and devices. A room or device without floorId belongs to the first floor. The last floor cannot be deleted. */
export function deleteFloor(doc: PlanDoc, id: string): PlanDoc {
  const floors = doc.floors ?? []; if (floors.length < 2 || !floors.some(f => f.id === id)) return doc;
  const first = floors[0].id, on = (x: { floorId?: string }) => (x.floorId || first) === id;
  const out: PlanDoc = { ...doc, floors: floors.filter(f => f.id !== id) };
  if (doc.rooms) out.rooms = doc.rooms.filter(r => !on(r));
  if (doc.devices) out.devices = doc.devices.filter(d => !on(d));
  if (doc.openings) out.openings = doc.openings.filter(o => !on(o));
  return out;
}

/** What deleting a floor takes with it, for the confirm text. */
export function floorContents(doc: PlanDoc, id: string): { rooms: number; devices: number; openings: number } {
  const first = doc.floors?.[0]?.id, on = (x: { floorId?: string }) => (x.floorId || first) === id;
  return { rooms: (doc.rooms ?? []).filter(on).length, devices: (doc.devices ?? []).filter(on).length, openings: (doc.openings ?? []).filter(on).length };
}
// ---- doors and windows (openings[]) of the Floor plan tab's editor ----

/** Add an opening (the document gets an openings[] when it had none). */
export function addOpening(doc: PlanDoc, o: Opening): PlanDoc { return { ...doc, openings: [...(doc.openings ?? []), o] }; }

/** Change fields of one opening; undefined values remove an optional field. Length is kept inside the limits of its type. */
export function updateOpening(doc: PlanDoc, id: string, patch: Partial<Opening>, unit = 1): PlanDoc {
  return {
    ...doc, openings: (doc.openings ?? []).map(o => {
      if (o.id !== id) return o;
      const n: Opening = { ...o };
      for (const [k, v] of Object.entries(patch)) { if (v === undefined || v === '' || v === false) delete (n as unknown as Record<string, unknown>)[k]; else (n as unknown as Record<string, unknown>)[k] = v; }
      n.length = Math.round(Math.min(MAX_LENGTH[n.type] * unit, Math.max(MIN_LENGTH[n.type] * unit, Number.isFinite(n.length) ? n.length : MIN_LENGTH[n.type] * unit)) * 10) / 10;
      return n;
    }),
  };
}

/** Remove an opening; the document loses its openings[] when it was the last one. */
export function deleteOpening(doc: PlanDoc, id: string): PlanDoc {
  const rest = (doc.openings ?? []).filter(o => o.id !== id);
  const out: PlanDoc = { ...doc }; if (rest.length > 0) out.openings = rest; else delete out.openings;
  return out;
}

/** Link an opening to a sensor (name and, when the host reports it, entity id), or unlink it with null. */
export function linkSensor(doc: PlanDoc, id: string, s: Pick<SecuritySensor, 'name' | 'entityId'> | null): PlanDoc {
  return updateOpening(doc, id, s ? { sensor: s.name, sensorEntity: s.entityId || undefined } : { sensor: undefined, sensorEntity: undefined });
}

/** Live state word of a sensor for lists and drop-downs. */
export const sensorWord = (s: Pick<SecuritySensor, 'online' | 'on' | 'class'>): string => !s.online ? 'offline' : s.on ? (s.class === 'garage_door' || s.class === 'door' || s.class === 'window' || s.class === 'opening' ? 'OPEN' : 'active') : 'closed';

export interface SensorChoice { sensor: SecuritySensor; group: 'current' | 'free' | 'taken'; takenBy?: string; label: string }

/** The drop-down of the opening `openingId`: its own sensor first, then door/window sensors nobody uses yet, then the ones another opening uses. Each with its live state. */
export function sensorChoices(doc: PlanDoc, openingId: string, sensors: SecuritySensor[]): SensorChoice[] {
  const ops = doc.openings ?? [], me = ops.find(o => o.id === openingId);
  const mine = me ? matchSensor(me, sensors) : undefined;
  const out: SensorChoice[] = [];
  const rank = { current: 0, free: 1, taken: 2 };
  for (const s of sensors) {
    if (!isOpeningSensor(s) && s !== mine) continue;
    const user = ops.find(o => o.id !== openingId && opensSensor(o, s));
    const group = s === mine ? 'current' : user ? 'taken' : 'free';
    out.push({ sensor: s, group, takenBy: user ? (user.label || TYPE_LABEL[user.type]) + ' (' + user.id + ')' : undefined, label: s.name + ' - ' + sensorWord(s) + (user ? ' - used by ' + (user.label || TYPE_LABEL[user.type]) : '') });
  }
  return out.sort((a, b) => rank[a.group] - rank[b.group] || a.sensor.name.localeCompare(b.sensor.name));
}

export interface OpeningRow { id: string; type: string; floor: string; label: string; sensor: string; state: string; warn: '' | 'no sensor' | 'sensor not found' }

/** One row per opening for the list view: what it is, where, which sensor and its live state, and a warning when the link is missing or broken. `sensors` null = the list could not be loaded (no warnings about unknown sensors then). */
export function openingRows(doc: PlanDoc, sensors: SecuritySensor[] | null): OpeningRow[] {
  const floorName = (id: string) => (doc.floors ?? []).find(f => f.id === id)?.name ?? id;
  return (doc.openings ?? []).map(o => {
    const linked = !!((o.sensor ?? '').trim() || (o.sensorEntity ?? '').trim()), s = sensors ? matchSensor(o, sensors) : undefined;
    const warn = !linked ? 'no sensor' : sensors && !s ? 'sensor not found' : '';
    return { id: o.id, type: TYPE_LABEL[o.type], floor: floorName(o.floorId), label: o.label ?? '', sensor: s?.name ?? o.sensor ?? o.sensorEntity ?? '', state: s ? sensorWord(s) : '', warn };
  });
}

/** Door and window sensors with no opening yet (the warning badge of the editor). */
export function unplacedDoorSensors(doc: PlanDoc, sensors: SecuritySensor[]): SecuritySensor[] {
  return sensors.filter(s => isOpeningSensor(s) && !(doc.openings ?? []).some(o => opensSensor(o, s)));
}

/** A length typed in the editor: a number inside the type's limits, else null. */
export function parseLength(text: string, type: Opening['type'], unit = 1): number | null {
  const t = text.trim(); if (!/^\d+(\.\d+)?$/.test(t)) return null;
  const n = Number(t); return n >= MIN_LENGTH[type] * unit && n <= MAX_LENGTH[type] * unit ? n : null;
}
/** An angle typed in the editor, any number of degrees (negative allowed); null when it is not a number. */
export function parseAngle(text: string): number | null { const t = text.trim(); return /^-?\d+(\.\d+)?$/.test(t) ? Number(t) : null; }

/** Wall segments of a plan SVG: the points of every polyline, polygon and line inside #walls (read with a DOMParser by the editor, so this takes the plain data). */
export function wallSegments(polylines: string[]): [{ x: number; y: number }, { x: number; y: number }][] {
  const out: [{ x: number; y: number }, { x: number; y: number }][] = [];
  for (const p of polylines) {
    const n = p.trim().split(/[\s,]+/).map(Number);
    if (n.length < 4 || n.length % 2 !== 0 || n.some(v => !Number.isFinite(v))) continue;
    for (let i = 0; i + 3 < n.length; i += 2) out.push([{ x: n[i], y: n[i + 1] }, { x: n[i + 2], y: n[i + 3] }]);
  }
  return out;
}

// ---- Guided Setup Wizard helpers (pure, unit tested) ----

export const WIZARD_STEPS = [
  'Home Assistant',
  'Rooms',
  'Speakers',
  'Floor plan',
  'Look',
  'Ready',
] as const;

export interface SetupFloor {
  id: string;
  name: string;
  level: number | null;
}

export interface SetupArea {
  id: string;
  name: string;
  floorId: string;
  lights: number;
  fans?: number;
  thermostats: number;
  media: number;
  scenes: number;
  cameras: number;
  sensors: number;
  locks?: number;
  covers?: number;
  switches?: number;
  scripts?: number;
}

export interface DiscoveredSpeaker {
  entityId: string;
  name: string;
  area: string;
  platform: string;
  state: string;
  kind: 'speaker' | 'tv' | 'media_app';
  configured: boolean;
  suggestedTv?: { appEntities: string[]; mediaEntities: string[] };
}

export interface WizardSpeakerSelection {
  entityId: string;
  name: string;
  area: string;
  platform: string;
  state: string;
  included: boolean;
  linkTv: boolean;
  suggestedTv?: { appEntities: string[]; mediaEntities: string[] };
}

/** Step index (0-based) of a `#/setup/N` hash; anything else is the first step. */
export function wizardStepFromHash(hash: string): number {
  const m = /^#?\/?setup\/(\d+)$/.exec((hash || '').trim());
  const n = m ? Number(m[1]) : 1;
  return Math.min(WIZARD_STEPS.length, Math.max(1, n)) - 1;
}

/** True when an authenticated session with setupNeeded should auto-enter `#/setup`. */
export function shouldAutoEnterSetup(
  session: { state?: string; setupNeeded?: boolean } | null | undefined,
  hash: string,
): boolean {
  if (!session || session.state !== 'authenticated' || session.setupNeeded !== true) return false;
  const route = (hash || '').replace(/^#\/?/, '').split('/')[0].toLowerCase();
  return route === '' || route === 'overview';
}

/** True when a URL points at localhost / loopback, which inside Docker points to the Floorboard container itself. */
export function isLocalhostUrl(url: string): boolean {
  const s = url.trim();
  if (!s) return false;
  let parsed: URL;
  try { parsed = new URL(s); } catch { return false; }
  const host = parsed.hostname.replace(/^\[|\]$/g, '').toLowerCase();
  return host === 'localhost' || host === '127.0.0.1' || host === '::1' || host === '0.0.0.0' || host.startsWith('127.');
}

/**
 * Toggle a single entity's excluded state in a pattern list.
 * When un-excluding an entity that is still matched by a wildcard glob, `coveredByWildcard` is true.
 */
export function toggleEntityExclude(
  patterns: string[],
  entityId: string,
  exclude: boolean,
): { patterns: string[]; coveredByWildcard: boolean } {
  const target = entityId.trim();
  const targetLow = target.toLowerCase();
  if (!target) return { patterns: patterns.slice(), coveredByWildcard: false };
  if (exclude) {
    if (matchesAny(patterns, target)) return { patterns: patterns.slice(), coveredByWildcard: false };
    return { patterns: [...patterns, target], coveredByWildcard: false };
  }
  const next = patterns.filter(p => p.trim().toLowerCase() !== targetLow);
  return { patterns: next, coveredByWildcard: matchesAny(next, target) };
}

/** Case-insensitive comparison of two exclude pattern lists (ignoring order/whitespace). */
export function arePatternListsEqual(a: string[], b: string[]): boolean {
  const norm = (list: string[]) => Array.from(new Set(list.map(s => s.trim().toLowerCase()).filter(Boolean))).sort();
  const na = norm(a), nb = norm(b);
  if (na.length !== nb.length) return false;
  return na.every((v, i) => v === nb[i]);
}

/** The counts of locks, shades and covers, switches, and scripts and buttons, as [count, label]; zero (or an older host) is left out. */
export function extraCounts(o: { locks?: number; covers?: number; switches?: number; scripts?: number }): [number, string][] {
  const word = (n: number | undefined, one: string, many: string): [number, string] => [n ?? 0, n === 1 ? one : many];
  return [word(o.locks, 'lock', 'locks'), word(o.covers, 'shade / cover', 'shades & covers'), word(o.switches, 'switch', 'switches'), word(o.scripts, 'script / action', 'scripts & actions')]
    .filter((x): x is [number, string] => x[0] as number > 0);
}

/** Group Home Assistant areas by HA floor (sorted by level, then name), with a fallback group for unassigned areas. */
export function groupAreasByFloor(
  floors: SetupFloor[],
  areas: SetupArea[],
): { floor: SetupFloor | null; areas: SetupArea[] }[] {
  const sortedFloors = [...floors].sort((a, b) => (a.level ?? 0) - (b.level ?? 0) || a.name.localeCompare(b.name));
  const byId = new Map<string, { floor: SetupFloor | null; areas: SetupArea[] }>();
  const groups: { floor: SetupFloor | null; areas: SetupArea[] }[] = [];
  for (const f of sortedFloors) {
    const g = { floor: f, areas: [] as SetupArea[] };
    byId.set(f.id.toLowerCase(), g);
    groups.push(g);
  }
  const other: SetupArea[] = [];
  for (const a of [...areas].sort((x, y) => x.name.localeCompare(y.name))) {
    const g = a.floorId ? byId.get(a.floorId.toLowerCase()) : undefined;
    if (g) g.areas.push(a);
    else other.push(a);
  }
  if (other.length > 0 || groups.length === 0) {
    groups.push({ floor: null, areas: other });
  }
  return groups;
}

/** Default short label for a floor level (G for 0, B for -1, B2 for -2, level number for positive). */
export function defaultShortLabelForLevel(level: number | undefined): string {
  if (level === undefined) return '';
  if (level < 0) return level === -1 ? 'B' : 'B' + Math.abs(level);
  if (level === 0) return 'G';
  return String(level);
}

/** Build initial speaker selections for Step 3 of the Setup Wizard. */
export function initialSpeakerSelections(
  discovered: DiscoveredSpeaker[],
  existingPlayers: Player[],
): WizardSpeakerSelection[] {
  const speakersOnly = discovered.filter(d => d.kind === 'speaker');
  const existingByEntity = new Map<string, Player>();
  for (const p of existingPlayers) {
    if (p.kind === 'ha' && typeof p.entityId === 'string' && p.entityId) {
      existingByEntity.set(p.entityId.toLowerCase(), p);
    }
  }
  const anyConfigured = speakersOnly.some(d => d.configured || existingByEntity.has(d.entityId.toLowerCase()))
    || existingByEntity.size > 0;

  return speakersOnly.map(d => {
    const existing = existingByEntity.get(d.entityId.toLowerCase());
    const hasSuggested = !!d.suggestedTv && ((d.suggestedTv.appEntities?.length ?? 0) > 0 || (d.suggestedTv.mediaEntities?.length ?? 0) > 0);
    return {
      entityId: d.entityId,
      name: existing?.name || d.name || d.entityId,
      area: d.area,
      platform: d.platform,
      state: d.state,
      included: anyConfigured ? (d.configured || !!existing) : true,
      linkTv: hasSuggested || (existing ? hasPlayerTv(existing) : false),
      suggestedTv: hasSuggested ? d.suggestedTv : undefined,
    };
  });
}

/** Build the `PUT /api/admin/players` payload from the wizard's speaker checkboxes, TV links, and auto-add toggle. */
export function buildWizardPlayersPayload(
  existingPlayers: Player[],
  selections: WizardSpeakerSelection[],
  autoAdd: boolean,
  existingAuto: Record<string, unknown> | null,
): { players: Player[]; haAutoPlayers?: Record<string, unknown> } {
  const byEntity = new Map<string, WizardSpeakerSelection>();
  for (const s of selections) byEntity.set(s.entityId.toLowerCase(), s);

  const seen = new Set<string>();
  let out: Player[] = [];

  for (const p of existingPlayers) {
    if (p.kind !== 'ha' || typeof p.entityId !== 'string') {
      out.push({ ...p });
      continue;
    }
    const key = p.entityId.toLowerCase();
    const sel = byEntity.get(key);
    if (!sel) {
      out.push({ ...p });
      continue;
    }
    seen.add(key);
    if (!sel.included) continue;
    let next: Player = { ...p, name: sel.name || p.name || sel.entityId };
    if (sel.linkTv) {
      if (!hasPlayerTv(next) && sel.suggestedTv) {
        next = setPlayerTv(next, {
          appEntities: sel.suggestedTv.appEntities,
          mediaEntities: sel.suggestedTv.mediaEntities,
        });
      }
    } else if (hasPlayerTv(next)) {
      next = setPlayerTv(next, { appEntities: [], mediaEntities: [] });
    }
    out.push(next);
  }

  for (const sel of selections) {
    const key = sel.entityId.toLowerCase();
    if (!sel.included || seen.has(key)) continue;
    out = addHaPlayer(out, { entityId: sel.entityId, name: sel.name });
    if (sel.linkTv && sel.suggestedTv) {
      const idx = out.length - 1;
      out[idx] = setPlayerTv(out[idx], {
        appEntities: sel.suggestedTv.appEntities,
        mediaEntities: sel.suggestedTv.mediaEntities,
      });
    }
  }

  const body: { players: Player[]; haAutoPlayers?: Record<string, unknown> } = { players: out };
  if (autoAdd) {
    const prevPlats = Array.isArray(existingAuto?.platforms) ? (existingAuto!.platforms as string[]) : [];
    const prevExclude = Array.isArray(existingAuto?.exclude) ? (existingAuto!.exclude as string[]) : [];
    body.haAutoPlayers = {
      ...(existingAuto || {}),
      platforms: prevPlats.length > 0 ? prevPlats : ['sonos', 'linkplay'],
      exclude: prevExclude,
    };
  }
  return body;
}