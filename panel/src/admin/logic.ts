// Pure helpers of the admin page (no DOM, no network) so they can be unit tested.

/** Same rule as the host (GlobRules.IsValid): an entity id pattern like light.kitchen_* . */
const PATTERN = /^[A-Za-z0-9_.*-]{1,120}$/;
export function isValidPattern(p: string): boolean { const t = p.trim(); return PATTERN.test(t) && t.includes('.'); }

/** Entity id glob (case-insensitive, * wildcard), the same semantics as ha.exclude on the host. */
export function globToRegExp(p: string): RegExp {
  return new RegExp('^' + p.trim().replace(/[.+?^${}()|[\]\\]/g, '\\$&').replace(/\*/g, '.*') + '$', 'i');
}
export function matchesAny(patterns: string[], id: string): boolean {
  for (const p of patterns) if (p.trim() && globToRegExp(p).test(id)) return true;
  return false;
}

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
export const MAPPED_DOMAINS = ['light', 'switch', 'scene', 'script', 'media_player', 'climate', 'camera', 'alarm_control_panel', 'binary_sensor'];

/** Live preview of an exclude list: what the draft patterns would hide. */
export function previewExcludes<T extends EntityRow>(entities: T[], patterns: string[], domain = ''): { excluded: T[]; kept: T[] } {
  const rx = patterns.filter(p => p.trim()).map(globToRegExp);
  const excluded: T[] = [], kept: T[] = [];
  for (const e of entities) {
    if (domain && e.domain !== domain) continue;
    if (e.disabled) continue;
    (rx.some(r => r.test(e.entityId)) ? excluded : kept).push(e);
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

export type Player = { id: string; name?: string; kind?: string; [k: string]: unknown };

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

export function movePlayer(players: Player[], i: number, dir: -1 | 1): Player[] {
  const j = i + dir; if (i < 0 || j < 0 || i >= players.length || j >= players.length) return players;
  const a = players.slice(); [a[i], a[j]] = [a[j], a[i]]; return a;
}
export function removePlayer(players: Player[], i: number): Player[] { return players.filter((_, k) => k !== i); }

/** Client-side checks before a save (the host repeats them): unique ids, names, urls. */
export function playerProblems(players: Player[]): string[] {
  const out: string[] = [], ids = new Set<string>();
  players.forEach((p, i) => {
    const at = `Speaker ${i + 1}`;
    if (!/^[A-Za-z0-9][A-Za-z0-9_-]{0,39}$/.test(p.id || '')) out.push(`${at}: the id must be 1-40 letters, digits, - or _`);
    else if (ids.has(p.id.toLowerCase())) out.push(`${at}: the id '${p.id}' is used twice`); else ids.add(p.id.toLowerCase());
    if ((p.kind || 'plexamp') === 'plexamp') { const e = validateUrl(String(p.url || '')); if (e) out.push(`${at}: url ${e}`); }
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
