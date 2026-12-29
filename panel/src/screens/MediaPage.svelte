<script lang="ts">
  // Media page (reference 13, Liquid Glass): clean cover art with title, artist and seek bar on a gradient at its foot, the transport buttons in a glass bar below the art, the library (with search) as a glass card.
  import Icon from '../components/Icon.svelte';
  import Equaliser from '../components/Equaliser.svelte';
  import Slider from '../components/Slider.svelte';
  import TvAppIcon from '../components/TvAppIcon.svelte';
  import { store } from '../lib/store.svelte';
  import { ui } from '../lib/ui.svelte';
  import { formatTime, interpolatePosition } from '../lib/model';
  import { untrack } from 'svelte';
  import { groupMembers, otherSourceName, planGroup, zonesFor, zoneState, type Zone } from '../lib/zones';
  import { PAGE, groupResults, headerKey, isSearchPath, shuffleable } from '../lib/browse';
  import type { BrowseItem } from '../lib/protocol';
  import { hasSound } from '../lib/player-audio';
  import { mediaIcon } from '../lib/media-icons';
  import { native, foldBox } from '../lib/native.svelte';
  import type { FoldTracks } from '../lib/native-core';

  const players = $derived(store.data.players);
  const now = $derived(store.tick);
  const nextRepeat = (r: string) => (r === 'off' ? 'all' : r === 'all' ? 'one' : 'off') as 'off' | 'all' | 'one';

  let chosen = $state('');
  const p = $derived(players.find((x) => x.id === chosen) ?? players.find((x) => x.online && x.state === 'playing') ?? players.find((x) => x.online) ?? players[0]);
  const pos = $derived(p ? interpolatePosition(p, now) : 0);
  const b = $derived(p ? store.browse[p.id] : undefined);
  /** Zones: media rooms with a source linked to this player, or (groupable speakers) every speaker that can join it. The group is the zones playing it. */
  const zones = $derived(p ? zonesFor(store.data.media, p.id) : []);
  const members = $derived(p ? groupMembers(zones, p.id) : []);
  function toggleZone(z: Zone) {
    if (!p) return;
    if (z.peer) { if (zoneState(z, p.id) === 'in') store.mediaLeave(z.m.id); else store.mediaJoin(z.m.id, z.primaryId!); return; }
    const want = new Set(members.map((x) => x.m.id)); if (want.has(z.m.id)) want.delete(z.m.id); else want.add(z.m.id);
    store.applyZoneOps(planGroup(zones, p.id, want));
  }
  const peer = $derived(!!zones[0]?.peer);
  const stateLabel = (z: Zone) => {
    const st = zoneState(z, p!.id);
    if (st === 'in') return members.length > 1 ? 'Grouped' : z.peer ? 'This speaker' : 'Playing';
    if (st === 'other') return z.peer && z.m.groupId ? 'Other group' : otherSourceName(z);
    return z.peer ? 'Not grouped' : 'Off';
  };
  function allRooms() { if (p) store.applyZoneOps(planGroup(zones, p.id, new Set(zones.map((z) => z.m.id)))); }
  let sel = $state('');   // last tapped library row
  let libW = $state(400), mpW = $state(900), mpH = $state(700), artW = $state(460);
  // A fold (the app reports it): the cover on the first page, library and volume on the second. Vertical: left | right, horizontal: above | below.
  let tr = $state<FoldTracks | null>(null);
  const fv = $derived(native.axis === 'vertical' && tr !== null), fh = $derived(native.axis === 'horizontal' && tr !== null);
  const narrow = $derived(libW < 470), stack = $derived(!fv && !fh && (mpW < 520 || (mpW < 760 && mpH > mpW * 1.15) || mpH < 600));   // under 600 px the two-column library would shrink to a sliver (200 % zoom)
  // upright tablets and foldables: art, library and volume fit the page without scrolling (the library keeps at least 200 px)
  let s2H = $state(110);
  const fitSide = $derived(mpH - 90 - 200 - 40 - s2H);
  const fits = $derived(stack && ui.form !== 'phone' && ui.form !== 'phone-landscape' && fitSide >= 220);
  /** The cover is always a square: as wide as its column, but never so big that art + transport bar overflow the page height. */
  const side = $derived(fh ? Math.max(120, Math.min(mpW - 8, (tr?.first ?? mpH / 2) - 90)) : fits ? Math.min(440, mpW - 8, fitSide) : stack ? Math.max(160, Math.min(440, mpW - 8, mpH * 0.5)) : Math.max(200, Math.min(artW, mpH - 100)));
  /** Scrolling page and no cover or TV app icon (plain line-in): a low strip with the title instead of a large empty square. */
  const hasTvApp = $derived(!!p && !!(p.appId?.trim() || p.appName?.trim()));
  const bare = $derived(stack && !fits && !!p && !p.artUrl && !hasTvApp && p.state !== 'stopped');

  // ---- search: debounced 300 ms while typing, Enter searches at once, X clears and goes back
  let q = $state(''); let timer: ReturnType<typeof setTimeout> | null = null;
  const searching = $derived(!!b && isSearchPath(b.path));
  function runSearch() { if (timer) { clearTimeout(timer); timer = null; } if (p && q.trim()) store.browser.search(p.id, q); }
  function onInput(e: Event) {
    q = (e.target as HTMLInputElement).value;
    if (timer) clearTimeout(timer); timer = null;
    if (!q.trim()) { if (p) store.browser.endSearch(p.id); return; }
    if (q.trim().length >= 2) timer = setTimeout(runSearch, 300);
  }
  function clearSearch() { q = ''; if (timer) { clearTimeout(timer); timer = null; } if (p) store.browser.endSearch(p.id); }
  $effect(() => { if (!searching && !timer && q) q = ''; });   // Back or Library home left the results
  const groups = $derived(searching && b ? groupResults(b.items) : []);

  // ---- idle cover grid: recently played albums (falls back to recently added), cached for the session, refreshed when playback stops
  const idle = $derived(!!p && p.state === 'stopped');
  const rs = $derived(p ? store.recentStates[p.id] : undefined);
  const tried = new Set<string>(); let lastState = '';
  $effect(() => {
    const pid = p?.id, st = p?.state, on = store.online && !!p?.online;
    if (!pid || !on || !st) return;
    untrack(() => {
      const s = store.recent.state(pid);
      const justStopped = !!lastState && lastState !== 'stopped' && st === 'stopped'; lastState = st;
      if (st !== 'stopped') return;
      if (justStopped || (s.items.length === 0 && !s.loading && !s.error && !tried.has(pid))) { tried.add(pid); store.recent.fetch(pid, 'recent-played', 'Recently Played', s.items.length > 0); }
    });
  });
  $effect(() => {
    const s = rs, pid = p?.id;
    if (!s || !pid || !idle) return;
    if (!s.loading && !s.error && s.reqId && s.path === 'recent-played' && s.items.length === 0) untrack(() => store.recent.fetch(pid, 'recent-added', 'Recently Added'));
  });
  let rgW = $state(380), rgH = $state(300);
  const cols = $derived(rgW >= 400 ? 3 : 2);
  const cell = $derived((rgW - (cols - 1) * 10) / cols);
  const nCover = $derived(cols * Math.max(1, Math.floor((rgH + 10) / (cell + 44 + 10))));
  const covers = $derived((rs?.items ?? []).filter((x) => x.itemKey).slice(0, nCover));
  const coversLoading = $derived(!!rs && rs.items.length === 0 && (rs.loading || !rs.error));
  function moreRecent() { if (!p) return; store.browser.openPath(p.id, { path: rs?.path || 'recent-played', title: rs?.title || 'Recently Played' }); }

  // open the library of every online player once, so the list is ready
  const started = new Set<string>();
  $effect(() => {
    for (const x of players) {
      if (x.online && store.online && !started.has(x.id)) { started.add(x.id); store.browser.show(x.id); }
      if (!x.online) started.delete(x.id);
    }
  });

  /** Icon of a library row without art: by menu path first, then by kind (folders in deeper levels get a folder). */
  const PATH_ICON: Record<string, string> = { playlists: 'list', artists: 'user', albums: 'albums', 'recent-added': 'sparkle', 'recent-played': 'clock', songs: 'media', favorites: 'heart', queue: 'queue', search: 'letters' };
  const KIND_ICON: Record<string, string> = { artist: 'user', album: 'albums', playlist: 'list', track: 'media', folder: 'folder', action: 'bolt' };
  /** Themed icon for a source or folder row (replaces its brand thumbnail); null keeps the picture. */
  const themeIcon = (it: BrowseItem): string | null => PATH_ICON[it.path ?? ''] ?? mediaIcon(it);
  const iconOf = (it: BrowseItem): string => PATH_ICON[it.path ?? ''] ?? KIND_ICON[it.kind] ?? 'media';
  const keyOf = (it: BrowseItem) => it.path ?? it.itemKey ?? it.title;
  const isNow = (it: BrowseItem) => !!p && p.state !== 'stopped' && ((it.kind === 'track' && !!p.title && it.title === p.title) || (it.kind === 'source' && !!p.sourceId && it.itemKey === 'source:' + p.sourceId));
  function tapRow(it: BrowseItem) {
    sel = keyOf(it);
    if (!p) return;
    if (it.path !== undefined) store.browser.openPath(p.id, it); else store.browser.play(p.id, it);
  }
</script>

{#if !p}
  <div class="card empty">
    No media players are connected to the host yet.
    <div class="small">Players appear here once the host reports them.</div>
  </div>
{:else if !p.online}
  <section class="card offline" data-testid="player-offline">
    <div class="card-title"><Icon name="media" />{p.name} offline <span class="pill bad grow-l"><span class="dot"></span>offline</span></div>
    <div class="stack">
      <div class="big-t">{p.name} is not reachable</div>
      <div class="hint">The host cannot reach the player. It keeps trying (every few seconds, slowing to once a minute) and this page comes back by itself when the player is online.</div>
      <div class="hint small">Check that the player is powered, on the network and that the host's player settings are right.</div>
    </div>
  </section>
{:else}
  <div class="mpw" bind:clientWidth={mpW} bind:clientHeight={mpH}>
  <div class="mp" class:stack class:scroll={stack && !fits} class:slim={!stack && mpW < 700} class:fits class:fv class:fh use:foldBox={{ fold: native.axis ? native.fold : null, on: (t) => (tr = t) }}>
    <section class="art" class:idle class:tight={artW < 340} bind:clientWidth={artW} data-testid="now-playing" style={stack && idle ? `height: ${fits ? side + 90 : Math.min(560, Math.max(320, mpH - 40))}px` : undefined}>
      <div class="stage" class:bare style={idle || bare ? undefined : `width: ${side}px; height: ${side}px`}>
      {#if idle}
        <div class="recent glass" data-testid="recent">
          <div class="rh"><span class="rt">{rs?.path === 'recent-added' ? 'Recently added' : 'Recently played'}</span><button class="more-l" onclick={moreRecent}>More<Icon name="chevron" size="sm" /></button></div>
          <div class="rg" style="grid-template-columns: repeat({cols}, minmax(0, 1fr))" bind:clientWidth={rgW} bind:clientHeight={rgH}>
            {#if covers.length === 0}
              {#each Array(nCover) as _, i (i)}<div class="rc sk" aria-hidden="true"><div class="cv"></div><div class="l1"></div><div class="l2"></div></div>{/each}
              {#if rs?.error}<div class="rerr" role="status">{rs.error}</div>{/if}
            {:else}
              {#each covers as it, i (i + ':' + it.itemKey)}
                <div class="rc">
                  <button class="cvb" aria-label="Play {it.title}" disabled={!store.online} onclick={() => store.recent.play(p!.id, it)}>
                    <span class="cv">{#if it.artUrl}<img src={store.artSrc(it.artUrl)} alt="" loading="lazy" />{:else}<Icon name="media" />{/if}</span>
                    <span class="ct">{it.title}</span><span class="ca">{it.subtitle}</span>
                  </button>
                  {#if shuffleable(it.itemKey)}<button class="shf" aria-label="Shuffle {it.title}" disabled={!store.online} onclick={() => store.recent.play(p!.id, it, true)}><Icon name="shuffle" size="sm" /></button>{/if}
                </div>
              {/each}
            {/if}
          </div>
        </div>
      {:else if p.artUrl}<img src={store.artSrc(p.artUrl)} alt="" />{:else if hasTvApp}<TvAppIcon appId={p.appId} appName={p.appName} />{:else}<div class="noart"><Icon name="media" size="lg" /></div>{/if}
      <div class="over">
        <div class="meta">
          <div class="ttl">{p.title || 'Nothing playing'}</div>
          <div class="sub">{[p.artist, p.album].filter(Boolean).join(' · ') || p.name}</div>
        </div>
        {#if p.durationMs > 0}
        <div class="seek" data-testid="seek">
          <Slider value={p.durationMs > 0 ? Math.min(1, pos / p.durationMs) : 0} label="Seek" disabled={!store.online || p.durationMs <= 0 || p.state === 'stopped'} onchange={(v, fin) => { if (fin) store.playerSeek(p.id, v); }} />
        </div>
        <div class="times"><span>{formatTime(pos)}</span><span>{p.durationMs > 0 ? formatTime(p.durationMs) : '--:--'}</span></div>
        {/if}
      </div>
      </div>
      <div class="transport glass" data-testid="transport" style={idle ? undefined : `width: ${Math.max(side, artW < 340 ? 300 : 340)}px; max-width: 100%`}>
          <button class="rbtn" aria-label="Stop" disabled={!store.online || p.state === 'stopped'} onclick={() => store.playerTransport(p.id, 'stop')}><Icon name="stop" /></button>
          <button class="rbtn" aria-label="Previous" disabled={!p.canPrev || !store.online} onclick={() => store.playerTransport(p.id, 'prev')}><Icon name="prev" /></button>
          <button class="rbtn main" aria-label={p.state === 'playing' ? 'Pause' : 'Play'} disabled={!store.online} onclick={() => store.playerTransport(p.id, 'playPause')}><Icon name={p.state === 'playing' ? 'pause' : 'play'} /></button>
          <button class="rbtn" aria-label="Next" disabled={!p.canNext || !store.online} onclick={() => store.playerTransport(p.id, 'next')}><Icon name="next" /></button>
          <button class="rbtn" class:lit={p.repeat !== 'off'} aria-pressed={p.repeat !== 'off'} aria-label="Repeat {p.repeat}" disabled={!store.online} onclick={() => store.playerMode(p.id, { repeat: nextRepeat(p.repeat) })}><Icon name="repeat" />{#if p.repeat === 'one'}<span class="one">1</span>{/if}</button>
      </div>
    </section>

    <section class="lib glass" class:narrow data-testid="browse" bind:clientWidth={libW}>
      <div class="search" role="search">
        <Icon name="search" />
        <input type="text" inputmode="search" enterkeyhint="search" autocomplete="off" autocapitalize="off" spellcheck="false" placeholder="Search artists, albums, songs" aria-label="Search the library"
          value={q} oninput={onInput} onkeydown={(e) => { if (e.key === 'Enter') runSearch(); }} disabled={!store.online} />
        {#if q}<button class="xbtn" aria-label="Clear search" onclick={clearSearch}><Icon name="close" size="sm" /></button>{/if}
      </div>
      <div class="lh">
        <div class="lh-top">
          {#if b && store.browser.canBack(p.id)}<button class="rbtn dk" aria-label="Back" onclick={() => store.browser.back(p.id)}><Icon name="back" /></button>{/if}
          <span class="bt">{b?.title || 'Library'}</span>
          {#if b && b.total > 0}<span class="cnt">{b.items.length} of {b.total}</span>{/if}
          <button class="rbtn dk home" aria-label="Browse albums" onclick={() => ui.open({ t: 'albums', player: p.id })}><Icon name="albums" /></button>
          {#if b && b.path !== ''}<button class="rbtn dk" aria-label="Library home" onclick={() => { q = ''; store.browser.home(p.id); }}><Icon name="list" /></button>{/if}
        </div>
        {#if b && headerKey(b.path)}
          <div class="lh-act">
            {#if headerKey(b.path)}
              <button class="btn primary" aria-label="Play {b.title}" disabled={!store.online} onclick={() => store.browser.play(p.id, { itemKey: headerKey(b.path), title: b.title })}><Icon name="play" size="sm" />Play</button>
              <button class="btn" aria-label="Shuffle {b.title}" disabled={!store.online} onclick={() => store.browser.play(p.id, { itemKey: headerKey(b.path), title: b.title }, true)}><Icon name="shuffle" size="sm" />Shuffle</button>
            {/if}
          </div>
        {/if}
      </div>
      {#if b?.notice}<div class="notice small" role="status">{b.notice}</div>{/if}
      {#if b?.error}
        <div class="err" role="alert" data-testid="browse-error"><div>{b.error}</div><button class="btn" onclick={() => store.browser.retry(p.id)}>Try again</button></div>
      {/if}
      {#snippet row(it: BrowseItem)}
        {@const key = keyOf(it)}
        {@const now_ = isNow(it)}
        {@const ti = themeIcon(it)}
        <div class="brow" class:cur={now_ || sel === key}>
          <button class="open" disabled={it.path === undefined && !it.itemKey} onclick={() => tapRow(it)}>
            <span class="thumb" class:tile={!!ti}>{#if ti}<Icon name={ti} />{:else if it.artUrl}<img src={store.artSrc(it.artUrl)} alt="" loading="lazy" />{:else}<Icon name={iconOf(it)} size="sm" />{/if}</span>
            <span class="txt"><span class="t">{it.title}</span>{#if it.subtitle}<span class="s">{it.subtitle}</span>{/if}</span>
            {#if now_}<Equaliser playing={p?.state === 'playing'} />{:else if it.path !== undefined}<Icon name="chevron" size="sm" />{/if}
          </button>
          {#if it.itemKey}
            {#if shuffleable(it.itemKey)}<button class="ibtn" aria-label="Shuffle {it.title}" disabled={!store.online} onclick={() => { sel = key; store.browser.play(p!.id, it, true); }}><Icon name="shuffle" size="sm" /></button>{/if}
            <button class="ibtn" aria-label="Play {it.title}" disabled={!store.online} onclick={() => { sel = key; store.browser.play(p!.id, it); }}><Icon name="play" size="sm" /></button>
          {/if}
        </div>
      {/snippet}
      <div class="blist">
        {#if searching}
          {#each groups as g (g.kind)}
            <div class="gh">{g.label}</div>
            {#each g.items as it, i (g.kind + i + ':' + keyOf(it))}{@render row(it)}{/each}
          {/each}
          {#if b && !b.loading && !b.error && b.items.length === 0}<div class="empty">No results for "{b.path.slice(7)}".</div>{/if}
        {:else}
          {#each b?.items ?? [] as it, i (i + ':' + keyOf(it))}{@render row(it)}{/each}
          {#if b && !b.loading && !b.error && b.items.length === 0}<div class="empty">Nothing here.</div>{/if}
        {/if}
        {#if b?.loading}<div class="loading hint" role="status" data-testid="browse-loading">{searching ? 'Searching...' : 'Loading...'}</div>{/if}
        {#if b && !searching && !b.loading && store.browser.hasMore(p.id)}<button class="btn more" onclick={() => store.browser.more(p.id)}>Show {Math.min(PAGE, b.total - b.items.length)} more</button>{/if}
      </div>
    </section>

    {#snippet sound(id: string)}<button class="mini sound" data-testid="sound-open" onclick={() => ui.open({ t: 'sound', player: id })}><Icon name="sliders" size="sm" />Sound</button>{/snippet}
    <section class="side2 glass-flat" bind:clientHeight={s2H}>
      {#if p.volume !== null && p.volume !== undefined}
        <div class="vol">
          <Icon name={p.volume === 0 ? 'mute' : 'speaker'} />{#if members.length > 1 && !peer}<span class="gv">Group</span>{/if}
          <Slider value={p.volume} label="{p.name} volume" disabled={!store.online} onchange={(v, fin) => store.playerVolume(p.id, v, fin)} />
          <span class="pct">{Math.round(p.volume * 100)}%</span>
          {#if hasSound(p)}{@render sound(p.id)}{/if}
        </div>
      {:else if hasSound(p)}<div class="vol">{@render sound(p.id)}</div>
      {/if}
      {#if zones.length > 0}
        <div class="zones" role="group" aria-label="Audio zones" data-testid="zones">
          <div class="zh"><span class="zl">Zones{members.length > 1 ? ' · ' + members.length + ' grouped' : ''}</span>
            <button class="mini" onclick={allRooms} disabled={!store.online || members.length === zones.length}>{peer ? 'All speakers' : 'All rooms'}</button>
            <button class="mini" aria-label="Edit group" onclick={() => ui.open({ t: 'zones', player: p.id })}><Icon name="users" size="sm" />Group</button></div>
          {#each zones as z (z.m.id)}
            {@const st = zoneState(z, p.id)}
            <span class="zone">
              <button class="zchip" class:in={st === 'in'} class:other={st === 'other'} aria-pressed={st === 'in'} disabled={!store.online || (z.m.id === z.primaryId && members.length < 2)} onclick={() => toggleZone(z)}>
                <span class="zn">{z.m.name}</span><span class="zs">{stateLabel(z)}</span></button>
              {#if z.m.canPower !== false}<button class="zpow" class:lit={z.m.power === 'on'} aria-pressed={z.m.power === 'on'} aria-label="{z.m.name} power" disabled={!store.online} onclick={() => store.mediaPower(z.m.id, z.m.power !== 'on')}><Icon name="power" size="sm" /></button>{/if}
            </span>
          {/each}
        </div>
      {/if}
      {#if players.length > 1}
        <div class="seg" role="group" aria-label="Player">{#each players as x (x.id)}<button class="chip" class:active={x.id === p.id} aria-pressed={x.id === p.id} onclick={() => (chosen = x.id)}>{x.name}</button>{/each}</div>
      {/if}
    </section>

  </div>
  </div>
{/if}

<style>
  .offline .big-t { font-size: 26px; font-weight: 300; }
  .grow-l { margin-left: auto; }
  /* large panels without a drop shadow: next to each other (and at the edge of a scroll area) the shadows showed as dark bands */
  .mpw { --glass-shadow: 0 0 0 transparent; position: relative; flex: 1; min-height: 0; min-width: 0; display: flex; }
  .mp { flex: 1; min-width: 0; min-height: 0; display: grid; grid-template-columns: clamp(320px, 32vw, 520px) minmax(0, 1fr); grid-template-rows: minmax(0, 1fr) auto; gap: 14px 20px; padding: 4px 4px 0 0; }
  .mp.slim { grid-template-columns: minmax(250px, 42fr) minmax(0, 58fr); column-gap: 14px; }
  .mp.stack { grid-template-columns: minmax(0, 1fr); grid-template-rows: auto; align-content: start; padding: 0; }
  /* One scroll area, as large as the page itself including its margins: the library is part of it, not a second scroll area inside. */
  .mp.scroll { display: flex; flex-direction: column; position: absolute; inset: calc(-1 * (var(--ct) + var(--bt))) calc(-1 * var(--cr)) calc(-1 * (var(--cb) + var(--bb))) calc(-1 * var(--cl)); padding: calc(var(--ct) + var(--bt)) var(--cr) calc(var(--cb) + var(--bb)) var(--cl); overflow-x: hidden; overflow-y: auto; overscroll-behavior: contain; }
  .mp.scroll > section { flex: none; }
  .mp.scroll .side2 { order: 1; }
  .mp.scroll .lib { order: 2; min-height: 0; max-height: none; overflow: visible; }
  .mp.scroll .blist { overflow: visible; flex: none; }
  .stage.bare { width: 100%; height: 132px; }
  .stage.bare .noart { inset: 0 18px auto auto; height: 100%; }
  .stage.bare .over { top: 0; justify-content: center; padding: 0 76px 0 20px; background: none; }
  .art { grid-row: 1 / 3; display: flex; flex-direction: column; align-items: center; gap: 12px; min-height: 0; min-width: 0; }
  .stage { flex: none; max-width: 100%; position: relative; border-radius: 30px; overflow: hidden; background: linear-gradient(160deg, #39454d, #20272c); box-shadow: inset 0 0 0 1px var(--glass-edge); }
  .mp.fits { overflow: hidden; grid-template-rows: auto minmax(0, 1fr) auto; padding-bottom: 8px; }
  .mp.fits .lib { min-height: 0; max-height: none; }
  .mp.fv { grid-template-columns: var(--f1) var(--fg) minmax(0, 1fr); column-gap: 0; padding-right: 0; }
  .mp.fv .lib, .mp.fv .side2 { grid-column: 3; }
  .mp.fh { grid-template-columns: minmax(0, 1fr); grid-template-rows: var(--f1) var(--fg) minmax(0, 1fr) auto; row-gap: 0; padding: 0; }
  .mp.fh .art { grid-row: 1; grid-column: 1; }
  .mp.fh .lib { grid-column: 1; grid-row: 3; }
  .mp.fh .side2 { grid-column: 1; grid-row: 4; margin-top: 10px; }
  .stack .art { grid-row: auto; width: 100%; justify-self: center; }
  .stage > img, .stage > :global(.tv-app-icon) { position: absolute; inset: 0; width: 100%; height: 100%; }
  .stage > img { object-fit: cover; }
  .art.idle .stage { flex: 1; width: 100%; min-height: 0; display: flex; flex-direction: column; padding: 12px; }
  .art.idle .over { display: none; }
  .art.idle .transport { align-self: stretch; }
  .recent { flex: 1; min-height: 0; border-radius: 26px; padding: 12px 12px 8px; display: flex; flex-direction: column; overflow: hidden; }
  .rh { display: flex; align-items: center; justify-content: space-between; padding: 0 4px 8px; flex: none; }
  .rt { font-size: 17px; font-weight: 500; }
  .more-l { display: inline-flex; align-items: center; gap: 2px; min-height: 44px; padding: 0 8px 0 12px; border: 0; background: none; color: var(--accent); font: inherit; font-size: 15px; border-radius: 20px; cursor: pointer; }
  .more-l:active { background: var(--btn-press); }
  .rg { flex: 1; min-height: 0; display: grid; gap: 10px; align-content: start; overflow: hidden; position: relative; }
  .rc { position: relative; min-width: 0; }
  .cvb { width: 100%; display: flex; flex-direction: column; text-align: left; background: none; border: 0; padding: 0; color: inherit; font: inherit; cursor: pointer; border-radius: 14px; transition: transform .2s var(--spring); }
  .cvb:active { transform: scale(.96); }
  .cv { display: grid; place-items: center; aspect-ratio: 1; border-radius: 14px; overflow: hidden; background: var(--glass-2); color: var(--muted); box-shadow: 0 6px 16px rgba(0,0,0,.28), inset 0 0 0 1px var(--glass-edge); }
  .cv img { width: 100%; height: 100%; object-fit: cover; }
  .ct { font-size: 13px; margin-top: 6px; line-height: 1.2; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .ca { font-size: 12px; line-height: 1.2; color: var(--muted); overflow: hidden; text-overflow: ellipsis; white-space: nowrap; min-height: 15px; }
  .shf { position: absolute; right: 6px; top: 6px; width: 34px; height: 34px; border-radius: 50%; border: 0; display: grid; place-items: center; color: #fff; background: rgba(20,24,28,.55); cursor: pointer; padding: 0; }
  .shf:active { background: rgba(20,24,28,.85); }
  .sk .cv { box-shadow: none; }
  .sk .l1, .sk .l2 { height: 10px; border-radius: 5px; background: var(--glass-2); margin-top: 8px; }
  .sk .l1 { width: 80%; } .sk .l2 { width: 55%; height: 8px; }
  .sk .cv, .sk .l1, .sk .l2 { animation: skel 1.4s ease-in-out infinite alternate; }
  @keyframes skel { from { opacity: .45; } to { opacity: 1; } }
  .rerr { position: absolute; left: 0; right: 0; bottom: 4px; text-align: center; font-size: 13px; color: var(--muted); }
  .noart { position: absolute; inset: 0; display: grid; place-items: center; color: var(--muted); }
  /* title, artist and seek bar sit at the foot of the art on a soft gradient; the cover stays clear above it */
  .over { position: absolute; left: 0; right: 0; bottom: 0; padding: 44px 18px 8px; color: #fff; display: flex; flex-direction: column; background: linear-gradient(180deg, rgba(10,12,15,0), rgba(10,12,15,.62) 52%, rgba(10,12,15,.8)); pointer-events: none; }
  .over .seek { pointer-events: auto; }
  .meta { min-width: 0; }
  .ttl { font-size: 20px; font-weight: 500; line-height: 1.2; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .sub { font-size: 14px; opacity: .8; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .seek { margin: -2px -18px 0; }
  .over .times { color: rgba(255,255,255,.75); margin-top: -12px; font-size: 13px; }
  .over :global(.slider .rail-bar) { background: rgba(255,255,255,.3); }
  .over :global(.slider .fill) { background: #fff; }
  .transport { flex: none; display: flex; align-items: center; justify-content: center; gap: 12px; padding: 8px 12px; border-radius: 34px; }
  .rbtn { position: relative; width: 50px; height: 50px; border-radius: 50%; border: 0; background: var(--glass-2); color: var(--ink); display: grid; place-items: center; cursor: pointer; padding: 0; transition: transform .2s var(--spring), background-color .15s; }
  .rbtn:active { background: var(--glass-3); transform: scale(.92); }
  .rbtn.main { width: 62px; height: 62px; background: var(--ink); color: var(--canvas); }
  .rbtn.lit { background: var(--accent); color: var(--on-accent); }
  .rbtn.dk { background: var(--glass-2); color: var(--ink); flex: none; width: 44px; height: 44px; }
  .rbtn:disabled { opacity: .4; }
  .rbtn { flex: none; }
  .tight .rbtn { width: 38px; height: 38px; }
  .tight .rbtn.main { width: 48px; height: 48px; }
  .tight .transport { gap: 4px; }
  .slim .transport { gap: 2px; padding: 8px 6px; }
  .tight .ttl { font-size: 18px; }
  .one { position: absolute; font-size: 11px; font-weight: 700; right: 11px; bottom: 10px; }

  .lib { grid-column: 2; grid-row: 1; border-radius: 30px; overflow: hidden; display: flex; flex-direction: column; min-height: 0; padding-top: 10px; }
  .stack .lib { grid-column: 1; grid-row: auto; }
  .lib .search { margin: 0 12px 4px; }
  .lh { display: flex; align-items: center; flex-wrap: wrap; gap: 6px 10px; padding: 6px 14px 8px 16px; flex: none; }
  .lh-top { display: flex; align-items: center; gap: 10px; min-width: 0; flex: 1 1 auto; }
  .bt { font-size: 18px; font-weight: 500; min-width: 0; line-height: 1.2; overflow: hidden; text-overflow: ellipsis; display: -webkit-box; -webkit-line-clamp: 2; line-clamp: 2; -webkit-box-orient: vertical; word-break: break-word; }
  .rbtn.home { margin-left: auto; }
  .lh-top .rbtn.dk { width: 44px; height: 44px; }
  .cnt { font-size: 13px; color: var(--muted); white-space: nowrap; flex: none; }
  .lh-act { display: flex; gap: 8px; flex: none; }
  .narrow .lh { flex-direction: column; align-items: stretch; }
  .narrow .lh-act { flex-wrap: wrap; }
  .narrow .lh-act .btn { flex: 1 1 0; min-width: 0; }
  .blist { flex: 1; min-height: 0; overflow-x: hidden; overflow-y: auto; display: flex; flex-direction: column; overscroll-behavior: contain; padding: 0 8px 10px; gap: 2px; }
  .gh { padding: 12px 10px 4px; font-size: 13px; font-weight: 600; color: var(--muted); }
  .brow { position: relative; display: flex; align-items: center; flex: none; border-radius: 16px; transition: background-color .2s; }
  .brow.cur { background: linear-gradient(90deg, rgba(3,169,244,.26), rgba(3,169,244,.10)); box-shadow: inset 0 1px 0 rgba(255,255,255,.14), inset 0 0 0 1px rgba(3,169,244,.35); }
  .brow.cur::before { content: ''; position: absolute; left: 0; top: 14px; bottom: 14px; width: 3px; border-radius: 2px; background: var(--accent); }
  .open { flex: 1; min-width: 0; min-height: 62px; display: flex; align-items: center; gap: var(--s3); text-align: left; background: none; border: 0; border-radius: 16px; color: inherit; font: inherit; padding: 0 var(--s2) 0 8px; }
  .open:active:not(:disabled) { background: var(--btn-press); }
  .thumb { width: 48px; height: 48px; flex: none; border-radius: 8px; background: var(--glass-2); display: grid; place-items: center; overflow: hidden; color: var(--muted); }
  .thumb.tile { background: var(--glass-sheen), var(--glass-2); color: var(--accent); box-shadow: inset 0 1px 0 var(--glass-hi), inset 0 0 0 1px var(--glass-edge); }
  .thumb img { width: 100%; height: 100%; object-fit: cover; }
  .txt { display: flex; flex-direction: column; min-width: 0; flex: 1; }
  .txt .t { font-size: 17px; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .txt .s { font-size: 13px; color: var(--muted); overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .ibtn { width: 46px; height: 46px; border-radius: 50%; flex: none; border: 0; background: none; color: inherit; display: grid; place-items: center; cursor: pointer; opacity: .85; }
  .ibtn:active { background: var(--btn-press); }
  .ibtn:disabled { opacity: .3; }
  .loading, .err, .notice { padding: var(--s3) var(--s4); }
  .err { display: flex; align-items: center; gap: var(--s4); color: var(--danger); }
  .notice { color: var(--muted); }
  .more { align-self: center; margin: var(--s3); flex: none; }
  .side2 { grid-column: 2; grid-row: 2; border-radius: 26px; padding: 4px 16px 10px; display: flex; flex-direction: column; gap: 6px; }
  .stack .side2 { grid-column: 1; grid-row: auto; }
  .vol { display: flex; align-items: center; min-height: 56px; }
  .zones { display: flex; flex-wrap: wrap; align-items: center; gap: 8px; padding: 2px 0 2px; }
  .zone { display: inline-flex; align-items: center; gap: 4px; }
  .zpow { width: 44px; height: 44px; border-radius: 50%; border: 0; display: grid; place-items: center; padding: 0; cursor: pointer; background: var(--glass-2); color: var(--muted); }
  .zpow.lit { background: var(--accent); color: var(--on-accent); }
  .zpow:active { transform: scale(.93); }
  .zpow:disabled { opacity: .4; }
  .zl { color: var(--muted); font-size: 14px; flex: 1; }
  .zh { width: 100%; display: flex; align-items: center; gap: 6px; }
  .mini { min-height: 44px; padding: 0 12px; border-radius: 22px; border: 0; background: var(--glass-2); color: var(--ink); font: inherit; font-size: 13px; display: inline-flex; align-items: center; gap: 6px; cursor: pointer; }
  .sound { flex: none; margin-left: 8px; }
  .mini:active { background: var(--glass-3); } .mini:disabled { opacity: .4; }
  .zchip { min-height: 48px; padding: 4px 16px; border-radius: 24px; border: 0; color: var(--ink); font: inherit; display: inline-flex; flex-direction: column; align-items: flex-start; justify-content: center; cursor: pointer; background: var(--glass-sheen), var(--glass-2); box-shadow: inset 0 1px 0 var(--glass-hi), inset 0 0 0 1px var(--glass-edge); transition: transform .2s var(--spring); }
  .zchip:active { transform: scale(.96); }
  .zchip.in { background: var(--accent); color: var(--on-accent); box-shadow: inset 0 1px 0 rgba(255,255,255,.35); }
  .zchip.other { box-shadow: inset 0 0 0 1.5px var(--glass-edge), inset 0 0 0 3px transparent; }
  .zn { font-size: 15px; line-height: 1.15; } .zs { font-size: 11px; opacity: .75; line-height: 1.1; max-width: 110px; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .gv { font-size: 12px; color: var(--muted); margin-left: 6px; }
  .zchip.in .zs { opacity: 1; }
  .rbtn.lit::after { content: ''; position: absolute; left: 50%; bottom: 5px; width: 4px; height: 4px; margin-left: -2px; border-radius: 50%; background: currentColor; }
  /* Glass Dark: a dark wash under the library and zones keeps their text readable over bright album art */
  :global(html:not([data-theme="light"]):not([data-style="studio"]):not(.lowpower)) .lib,
  :global(html:not([data-theme="light"]):not([data-style="studio"]):not(.lowpower)) .side2 { background: var(--glass-sheen), rgba(12,16,20,.55); }
  @media (prefers-reduced-motion: reduce) { .sk .cv, .sk .l1, .sk .l2 { animation: none; } }
</style>
