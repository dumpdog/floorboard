import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { BrowseController, PAGE, groupResults, isSearchPath, type BrowseState } from './browse';
import { applyDelta, applySnapshot, emptyModel } from './model';
import type { Browse, CommandInput } from './protocol';

const item = (n: number, extra: Record<string, unknown> = {}) => ({ title: 'Item ' + n, subtitle: '', artUrl: '', kind: 'album' as const, path: 'album/' + n, itemKey: 'album:' + n, ...extra });
const msg = (reqId: string, o: Partial<Browse> = {}): Browse => ({ v: 1, type: 'browse', reqId, player: 'p1', path: '', title: 'Library', items: [item(1), item(2)], total: 2, start: 0, ...o });

function rig() {
  const states: Record<string, BrowseState> = {}; const sent: CommandInput[] = [];
  const c = new BrowseController(states, (x) => sent.push(x), 1000);
  const last = () => sent[sent.length - 1] as Extract<CommandInput, { cmd: 'player.browse' }>;
  return { c, states, sent, last };
}

describe('BrowseController', () => {
  beforeEach(() => { vi.useFakeTimers(); });
  afterEach(() => { vi.useRealTimers(); });

  it('show() requests the root once and shows loading until the answer arrives', () => {
    const { c, sent, last } = rig();
    c.show('p1'); c.show('p1');
    expect(sent).toHaveLength(1); expect(last()).toMatchObject({ cmd: 'player.browse', player: 'p1', path: '', start: 0, count: PAGE });
    expect(c.state('p1').loading).toBe(true);
    c.onBrowse(msg(last().reqId));
    expect(c.state('p1')).toMatchObject({ loading: false, error: '', total: 2, title: 'Library' }); expect(c.state('p1').items).toHaveLength(2);
  });

  it('drills down, goes back through the trail and home', () => {
    const { c, last } = rig();
    c.show('p1'); c.onBrowse(msg(last().reqId));
    c.openPath('p1', { path: 'albums', title: 'Albums' });
    expect(last()).toMatchObject({ path: 'albums', start: 0 }); expect(c.state('p1').items).toEqual([]);
    c.onBrowse(msg(last().reqId, { path: 'albums', title: 'Albums' }));
    c.openPath('p1', { path: 'album/10', title: 'Abbey' });
    expect(c.canBack('p1')).toBe(true); expect(c.state('p1').trail.map((t) => t.path)).toEqual(['', 'albums']);
    c.back('p1'); expect(last()).toMatchObject({ path: 'albums' }); expect(c.state('p1').title).toBe('Albums');
    c.back('p1'); expect(last()).toMatchObject({ path: '' }); expect(c.canBack('p1')).toBe(false);
    c.openPath('p1', { path: 'x', title: 'X' }); c.home('p1'); expect(last().path).toBe(''); expect(c.state('p1').trail).toEqual([]);
  });

  it('pages with start/count and appends; a first page replaces', () => {
    const { c, last } = rig();
    const page = (from: number, n: number) => Array.from({ length: n }, (_, i) => item(from + i));
    c.show('p1'); c.onBrowse(msg(last().reqId, { items: page(0, PAGE), total: 120, start: 0 }));
    expect(c.hasMore('p1')).toBe(true);
    c.more('p1'); expect(last()).toMatchObject({ start: PAGE, count: PAGE, path: '' });
    c.more('p1'); expect(c.state('p1').loading).toBe(true);   // second more while loading is ignored
    c.onBrowse(msg(last().reqId, { items: page(PAGE, PAGE), total: 120, start: PAGE }));
    expect(c.state('p1').items).toHaveLength(2 * PAGE);
    c.more('p1'); c.onBrowse(msg(last().reqId, { items: page(2 * PAGE, 20), total: 120, start: 2 * PAGE }));
    expect(c.state('p1').items).toHaveLength(120); expect(c.hasMore('p1')).toBe(false);
  });

  it('ignores answers to old or foreign requests', () => {
    const { c, last } = rig();
    c.show('p1'); const first = last().reqId;
    c.openPath('p1', { path: 'albums', title: 'Albums' });
    c.onBrowse(msg(first, { items: [item(9)], total: 1 }));   // late answer for the root
    expect(c.state('p1').items).toEqual([]); expect(c.state('p1').loading).toBe(true);
    c.onBrowse(msg('someone-else', { items: [item(9)] })); expect(c.state('p1').items).toEqual([]);
  });

  it('turns an error with the browse reqId into a visible error and a retry', () => {
    const { c, last, sent } = rig();
    c.show('p1'); const id = last().reqId;
    expect(c.onError('Plex token missing', id)).toBe(true);
    expect(c.state('p1')).toMatchObject({ loading: false, error: 'Plex token missing' });
    c.retry('p1'); expect(sent).toHaveLength(2); expect(c.state('p1')).toMatchObject({ loading: true, error: '' });
    expect(c.onError('no req id')).toBe(false); expect(c.onError('stranger', 'zzz')).toBe(false);   // those go to the store's hello path
  });

  it('times out when the host never answers', () => {
    const { c } = rig(); c.show('p1');
    vi.advanceTimersByTime(1001);
    expect(c.state('p1').loading).toBe(false); expect(c.state('p1').error).toMatch(/No answer/);
  });

  it('play sends the itemKey with a reqId, shows a notice and takes the error', () => {
    const { c, sent } = rig();
    c.play('p1', { itemKey: 'album:10', title: 'Abbey' }, true);
    const cmd = sent[0] as Extract<CommandInput, { cmd: 'player.play' }>;
    expect(cmd).toMatchObject({ cmd: 'player.play', player: 'p1', itemKey: 'album:10', shuffle: true }); expect(c.state('p1').notice).toContain('Abbey');
    expect(c.onError('Player refused', cmd.reqId)).toBe(true); expect(c.state('p1').notice).toBe('Player refused');
    c.play('p1', { title: 'no key' }); expect(sent).toHaveLength(1);
  });
});

describe('player deltas without seq', () => {
  it('apply immediately and do not move the model seq', () => {
    const m = emptyModel();
    applySnapshot(m, { v: 1, type: 'snapshot', seq: 4, rooms: [], lights: [], scenes: [], media: [], players: [{ id: 'p1', name: 'P', kind: 'player', online: false, state: 'stopped', title: '', artist: '', album: '', artUrl: '', durationMs: 0, positionMs: 0, positionAt: 0, shuffle: false, repeat: 'off', canNext: false, canPrev: false, volume: null }] });
    expect(applyDelta(m, { v: 1, type: 'delta', changes: [{ k: 'player', id: 'p1', prop: 'online', value: true }, { k: 'player', id: 'p1', prop: 'title', value: 'Song' }] })).toBe('ok');
    expect(m.players[0]).toMatchObject({ online: true, title: 'Song' }); expect(m.seq).toBe(4);
    expect(applyDelta(m, { v: 1, type: 'delta', changes: [{ k: 'player', id: 'zz', prop: 'online', value: true }] })).toBe('unknown');
    expect(applyDelta(m, { v: 1, type: 'delta', seq: 5, changes: [] })).toBe('ok');
  });
});

describe('search', () => {
  beforeEach(() => { vi.useFakeTimers(); });
  afterEach(() => { vi.useRealTimers(); });
  const lastSearch = (sent: CommandInput[]) => sent[sent.length - 1] as Extract<CommandInput, { cmd: 'player.search' }>;

  it('sends player.search, shows the results and Back returns to where it started; a new search does not stack', () => {
    const { c, sent, last } = rig();
    c.show('p1'); c.onBrowse(msg(last().reqId));
    c.openPath('p1', { path: 'albums', title: 'Albums' }); c.onBrowse(msg(last().reqId, { path: 'albums', title: 'Albums' }));
    c.search('p1', '  deadmau5 ');
    expect(lastSearch(sent)).toMatchObject({ cmd: 'player.search', player: 'p1', query: 'deadmau5' });
    expect(c.state('p1')).toMatchObject({ path: 'search:deadmau5', title: 'Search: deadmau5', loading: true }); expect(c.inSearch('p1')).toBe(true);
    c.onBrowse(msg(lastSearch(sent).reqId, { path: 'search:deadmau5', title: 'Search: deadmau5' })); expect(c.state('p1').items).toHaveLength(2);
    const depth = c.state('p1').trail.length;
    c.search('p1', 'daft'); expect(c.state('p1').trail).toHaveLength(depth); expect(lastSearch(sent).query).toBe('daft');
    c.endSearch('p1'); expect(sent[sent.length - 1]).toMatchObject({ cmd: 'player.browse', path: 'albums' }); expect(c.inSearch('p1')).toBe(false);
  });

  it('ignores an empty query, retries as a search and clips long queries', () => {
    const { c, sent } = rig();
    c.search('p1', '   '); expect(sent).toHaveLength(0);
    c.search('p1', 'x'.repeat(300)); expect(lastSearch(sent).query).toHaveLength(100);
    c.retry('p1'); expect(lastSearch(sent).cmd).toBe('player.search');
    expect(isSearchPath('search:a')).toBe(true); expect(isSearchPath('search/artists')).toBe(false);
  });

  it('groups results by kind in a fixed order', () => {
    const k = (kind: string, title: string) => ({ title, subtitle: '', artUrl: '', kind: kind as 'album' });
    const g = groupResults([k('track', 't'), k('album', 'a'), k('artist', 'x'), k('playlist', 'p'), k('folder', 'f')]);
    expect(g.map((x) => x.label)).toEqual(['Artists', 'Albums', 'Tracks', 'Playlists', 'Other']);
    expect(groupResults([k('album', 'a')]).map((x) => x.label)).toEqual(['Albums']); expect(groupResults([])).toEqual([]);
  });
});

describe('fetch (idle cover grid)', () => {
  it('loads one list with its own id prefix, keeps cached items while refreshing, ignores other controller answers', () => {
    const sent: CommandInput[] = []; const states: Record<string, BrowseState> = {};
    const r = new BrowseController(states, (c) => sent.push(c), 1000, 'r'); const lib = new BrowseController({}, () => {}, 1000, 'b');
    r.fetch('p1', 'recent-played', 'Recently Played');
    const first = sent[0] as { reqId: string; path: string }; expect(first.reqId.startsWith('rp1-')).toBe(true); expect(first.path).toBe('recent-played');
    r.onBrowse(msg(first.reqId, { path: 'recent-played' })); expect(r.state('p1').items).toHaveLength(2);
    lib.onBrowse(msg(first.reqId)); // other controller: nothing to do
    r.fetch('p1', 'recent-played', 'Recently Played', true); expect(r.state('p1').items).toHaveLength(2); expect(r.state('p1').loading).toBe(true);
    r.fetch('p1', 'recent-added', 'Recently Added'); expect(r.state('p1').items).toHaveLength(0); expect(r.canBack('p1')).toBe(false);
  });
});
