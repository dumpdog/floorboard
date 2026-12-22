<script lang="ts">
  // Album-art grid over the player's library (reference 14). Tabs are the library's top-level folders (Playlists, Artists, Albums ...).
  import Icon from '../components/Icon.svelte';
  import { store } from '../lib/store.svelte';
  import { PAGE, headerKey, shuffleable } from '../lib/browse';
  import type { BrowseItem } from '../lib/protocol';

  let { player }: { player: string } = $props();
  const b = $derived(store.browse[player]);
  let tabs = $state<BrowseItem[]>([]);
  $effect(() => { if (!b) store.browser.show(player); });
  $effect(() => { if (b && b.path === '' && !b.loading && b.items.length > 0) tabs = b.items.filter((i) => i.path !== undefined); });
  // active tab = the first level below the root
  const activePath = $derived(!b ? '' : b.trail.length >= 2 ? b.trail[1].path : b.trail.length === 1 ? b.path : '');
  function pick(t: BrowseItem) { store.browser.home(player); store.browser.openPath(player, t); }
  function tap(it: BrowseItem) { if (it.path !== undefined) store.browser.openPath(player, it); else if (it.itemKey) store.browser.play(player, it); }
</script>
<div class="ap" data-testid="albums-popup">
  {#if tabs.length > 0}
    <div class="tabs" role="group" aria-label="Library sections">
      {#each tabs as t (t.path)}<button aria-pressed={activePath === t.path} class:on={activePath === t.path} onclick={() => pick(t)}>{t.title}</button>{/each}
    </div>
  {/if}
  {#if b}
    <div class="bar">
      {#if store.browser.canBack(player)}<button class="btn icon-only" aria-label="Back" onclick={() => store.browser.back(player)}><Icon name="back" /></button>{/if}
      <span class="bt">{b.title || 'Library'}</span>
      {#if b.total > 0}<span class="hint small">{b.items.length} of {b.total}</span>{/if}
      <span class="grow"></span>
      {#if headerKey(b.path)}
        <button class="btn primary" aria-label="Play {b.title}" disabled={!store.online} onclick={() => store.browser.play(player, { itemKey: headerKey(b.path), title: b.title })}><Icon name="play" size="sm" />Play</button>
        <button class="btn" aria-label="Shuffle {b.title}" disabled={!store.online} onclick={() => store.browser.play(player, { itemKey: headerKey(b.path), title: b.title }, true)}><Icon name="shuffle" size="sm" />Shuffle</button>
      {/if}
    </div>
    {#if b.notice}<div class="hint small" role="status">{b.notice}</div>{/if}
    {#if b.error}<div class="err" role="alert"><span>{b.error}</span><button class="btn" onclick={() => store.browser.retry(player)}>Try again</button></div>{/if}
    <div class="grid">
      {#each b.items as it, i (i + ':' + (it.path ?? it.itemKey ?? it.title))}
        <div class="cell">
        <button class="cover" disabled={it.path === undefined && !it.itemKey} onclick={() => tap(it)} aria-label={it.title}>
          {#if it.artUrl}<img src={store.artSrc(it.artUrl)} alt="" loading="lazy" />{:else}<span class="ph"><Icon name="media" /></span>{/if}
          <span class="cap"><b>{it.title}</b>{#if it.subtitle}<i>{it.subtitle}</i>{/if}</span>
        </button>
          {#if shuffleable(it.itemKey)}<button class="sh" aria-label="Shuffle {it.title}" disabled={!store.online} onclick={() => store.browser.play(player, it, true)}><Icon name="shuffle" size="sm" /></button>{/if}
        </div>
      {/each}
    </div>
    {#if b.loading}<div class="hint msg" role="status">Loading...</div>{/if}
    {#if !b.loading && !b.error && b.items.length === 0}<div class="empty">Nothing here.</div>{/if}
    {#if !b.loading && store.browser.hasMore(player)}<button class="btn more" onclick={() => store.browser.more(player)}>Show {Math.min(PAGE, b.total - b.items.length)} more</button>{/if}
  {/if}
</div>
<style>
  .ap { width: min(760px, calc(100vw - 80px)); height: min(640px, calc(100vh - 140px)); overflow-y: auto; display: flex; flex-direction: column; overscroll-behavior: contain; }
  .tabs { display: flex; position: sticky; top: 0; z-index: 2; background: var(--popup); border-bottom: 1px solid var(--hairline); flex: none; overflow-x: auto; }
  :global(html.lowpower) .tabs { background: linear-gradient(var(--popup), var(--popup)), var(--canvas); }
  .tabs button { flex: 1 0 auto; min-height: 48px; padding: 0 20px; border: 0; background: none; color: var(--muted); font-size: 14px; cursor: pointer; border-bottom: 2px solid transparent; }
  .tabs button.on { color: var(--ink); border-bottom-color: var(--ink); }
  .bar { display: flex; align-items: center; gap: var(--s3); padding: var(--s3) var(--s4) var(--s2); }
  .bt { font-weight: 500; min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .grid { display: grid; grid-template-columns: repeat(4, 1fr); gap: 6px; padding: 6px 10px 10px; }
  .cell { position: relative; min-width: 0; }
  .cover { border-radius: 14px; width: 100%; display: block; }
  @media (max-width: 640px) { .grid { grid-template-columns: repeat(3, 1fr); } }
  .cover { position: relative; aspect-ratio: 1; border: 0; padding: 0; background: var(--input); overflow: hidden; cursor: pointer; color: #fff; text-align: left; }
  .cover img { width: 100%; height: 100%; object-fit: cover; display: block; }
  .cover:active { transform: scale(.97); }
  .ph { display: grid; place-items: center; width: 100%; height: 100%; color: var(--muted); }
  .cap { position: absolute; left: 0; right: 0; bottom: 0; padding: 22px 8px 6px; background: linear-gradient(180deg, transparent, rgba(0,0,0,.78)); display: flex; flex-direction: column; }
  .cap b { font-size: 13px; font-weight: 500; line-height: 1.15; max-height: 30px; overflow: hidden; }
  .cap i { font-style: normal; font-size: 11px; opacity: .75; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .sh { position: absolute; top: 4px; right: 4px; width: 44px; height: 44px; border-radius: 50%; background: rgba(0,0,0,.55); display: grid; place-items: center; border: 0; padding: 0; color: #fff; cursor: pointer; }
  .err { display: flex; align-items: center; gap: var(--s4); color: var(--danger); padding: var(--s2) var(--s4); }
  .msg { padding: var(--s3) var(--s4); }
  .more { align-self: center; margin: var(--s3); flex: none; }
</style>
