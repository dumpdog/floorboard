import type { Browse, BrowseItem, CommandInput } from './protocol';

export const PAGE = 50;
export const SEARCH = 'search:';
export const isSearchPath = (p: string): boolean => p.startsWith(SEARCH);
export const TIMEOUT_MS = 15000;

export interface Crumb { path: string; title: string }

/** Browse state of one player (plain data, so a Svelte $state proxy can wrap it). */
export interface BrowseState {
  open: boolean;
  path: string;
  title: string;
  items: BrowseItem[];
  total: number;
  loading: boolean;
  error: string;
  /** parents of the current path, root first */
  trail: Crumb[];
  reqId: string;
  /** last play request: shown as a short notice */
  notice: string;
}

export const newBrowseState = (): BrowseState => ({ open: false, path: '', title: '', items: [], total: 0, loading: false, error: '', trail: [], reqId: '', notice: '' });

/**
 * Browse logic of the Media page, UI free so it can be tested: open / back / more / play, a request id per request (late answers are
 * ignored), paging by start/count, a timeout, and errors that carry a reqId land here instead of triggering a hello.
 */
export class BrowseController {
  private n = 0;
  private timers = new Map<string, ReturnType<typeof setTimeout>>();
  private playReq = new Map<string, string>();   // reqId -> player id
  constructor(private states: Record<string, BrowseState>, private send: (c: CommandInput) => void, private timeoutMs = TIMEOUT_MS, private idPrefix = 'b') {}

  state(player: string): BrowseState { if (!this.states[player]) this.states[player] = newBrowseState(); return this.states[player]; }

  private nextId(player: string): string { return this.idPrefix + player + '-' + ++this.n; }

  private request(player: string, path: string, start: number): void {
    const s = this.state(player);
    const reqId = this.nextId(player);
    this.clearTimer(s.reqId);
    s.reqId = reqId; s.loading = true; s.error = '';
    this.timers.set(reqId, setTimeout(() => {
      if (s.reqId === reqId && s.loading) { s.loading = false; s.error = 'No answer from the host. Try again.'; }
    }, this.timeoutMs));
    if (isSearchPath(path)) this.send({ cmd: 'player.search', player, reqId, query: path.slice(SEARCH.length), count: 12 });
    else this.send({ cmd: 'player.browse', player, reqId, path, start, count: PAGE });
  }

  /** Free-text search in the player's library. The result list replaces the current one; Back returns to where the search started, a new search does not stack. */
  search(player: string, query: string): void {
    const q = query.trim().slice(0, 100); if (!q) return;
    const s = this.state(player);
    if (!isSearchPath(s.path)) s.trail = [...s.trail, { path: s.path, title: s.title }];
    s.items = []; s.total = 0; s.title = 'Search: ' + q; s.path = SEARCH + q;
    this.request(player, s.path, 0);
  }

  inSearch(player: string): boolean { return isSearchPath(this.state(player).path); }

  /** Leave the search results (back to the list the search started from). */
  endSearch(player: string): void { if (this.inSearch(player)) this.back(player); }

  private clearTimer(reqId: string): void { const t = this.timers.get(reqId); if (t) { clearTimeout(t); this.timers.delete(reqId); } }

  /** Load one list (page 1) without a trail: used by the idle cover grid, which has its own controller. */
  fetch(player: string, path: string, title = '', keepItems = false): void {
    const s = this.state(player); s.trail = []; if (!keepItems) { s.items = []; s.total = 0; } s.title = title; s.path = path;
    this.request(player, path, 0);
  }

  /** Open the browser at the root (first time) or leave it as it was. */
  show(player: string): void {
    const s = this.state(player); s.open = true;
    if (s.items.length === 0 && !s.loading) this.request(player, '', 0);
  }

  hide(player: string): void { this.state(player).open = false; }

  /** Drill into an item that has a path. */
  openPath(player: string, item: { path?: string; title: string }): void {
    const s = this.state(player); if (item.path === undefined) return;
    s.trail = [...s.trail, { path: s.path, title: s.title }];
    s.items = []; s.total = 0; s.title = item.title; s.path = item.path;
    this.request(player, item.path, 0);
  }

  canBack(player: string): boolean { return this.state(player).trail.length > 0; }

  back(player: string): void {
    const s = this.state(player); const prev = s.trail[s.trail.length - 1]; if (!prev) return;
    s.trail = s.trail.slice(0, -1); s.items = []; s.total = 0; s.path = prev.path; s.title = prev.title;
    this.request(player, prev.path, 0);
  }

  home(player: string): void {
    const s = this.state(player); s.trail = []; s.items = []; s.total = 0; s.path = ''; s.title = '';
    this.request(player, '', 0);
  }

  hasMore(player: string): boolean { const s = this.state(player); return s.items.length < s.total; }

  more(player: string): void {
    const s = this.state(player); if (s.loading || !this.hasMore(player)) return;
    this.request(player, s.path, s.items.length);
  }

  retry(player: string): void { const s = this.state(player); this.request(player, s.path, s.items.length); }

  play(player: string, item: { itemKey?: string; title: string }, shuffle = false): void {
    if (!item.itemKey) return;
    const s = this.state(player);
    const reqId = this.nextId(player); this.playReq.set(reqId, player);
    s.notice = 'Starting ' + item.title + '...';
    this.send({ cmd: 'player.play', player, reqId, itemKey: item.itemKey, ...(shuffle ? { shuffle: true } : {}) });
    setTimeout(() => { if (this.playReq.delete(reqId) && s.notice.startsWith('Starting')) s.notice = ''; }, 6000);
  }

  /** A browse message from the host. Answers to other requests (another panel, an older request) are ignored. */
  onBrowse(m: Browse): void {
    const s = this.states[m.player]; if (!s || m.reqId !== s.reqId) return;
    this.clearTimer(m.reqId);
    s.loading = false; s.error = '';
    s.total = m.total; s.title = m.title || s.title;
    s.items = m.start > 0 && m.start === s.items.length ? [...s.items, ...m.items] : m.items;
  }

  /** An error with a reqId. Returns true when it belonged to a browse or play request (so the store must not say hello). */
  onError(message: string, reqId?: string): boolean {
    if (!reqId) return false;
    const play = this.playReq.get(reqId);
    if (play) { this.playReq.delete(reqId); this.state(play).notice = message; return true; }
    for (const s of Object.values(this.states)) {
      if (s.reqId === reqId) { this.clearTimer(reqId); s.loading = false; s.error = message; return true; }
    }
    return false;
  }
}

/** itemKey for the list that a browse path shows (album/ID, playlist/ID, artist/ID), so the header can offer Play and Shuffle. '' for other paths. */
export function headerKey(path: string): string {
  const m = /^(album|playlist|artist)\/(\d+)$/.exec(path);
  return m ? m[1] + ':' + m[2] : '';
}

/** Shuffle only makes sense for things that hold several tracks. */
export function shuffleable(itemKey?: string): boolean { return !!itemKey && /^(album|playlist|artist):/.test(itemKey); }

export interface ResultGroup { kind: string; label: string; items: BrowseItem[] }
const GROUPS: [string, string][] = [['artist', 'Artists'], ['album', 'Albums'], ['track', 'Tracks'], ['playlist', 'Playlists']];
/** Search results in sections (Artists, Albums, Tracks, Playlists), empty sections left out; unknown kinds go last under "Other". */
export function groupResults(items: BrowseItem[]): ResultGroup[] {
  const out: ResultGroup[] = GROUPS.map(([kind, label]) => ({ kind, label, items: items.filter((i) => i.kind === kind) }));
  const known = new Set(GROUPS.map((g) => g[0]));
  out.push({ kind: 'other', label: 'Other', items: items.filter((i) => !known.has(i.kind)) });
  return out.filter((g) => g.items.length > 0);
}
