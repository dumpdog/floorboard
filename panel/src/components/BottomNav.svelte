<script lang="ts">
  // Bottom navigation bar for phones and foldables: icon + label, >= 48 px targets, safe-area padding.
  // Every item keeps its size. When they do not all fit the row scrolls sideways (snap, momentum, faded edges); the active page is scrolled into view.
  import { onMount, tick } from 'svelte';
  import Icon from './Icon.svelte';
  import { store } from '../lib/store.svelte';
  import { ui } from '../lib/ui.svelte';
  import { securityLevel } from '../lib/security';
  import { alarmNavLabel } from '../lib/model';
  import { navItems, rowOverflows, scrollEdges, scrollTargetFor } from '../lib/nav';

  const d = $derived(store.data);
  const route = $derived(store.route);
  const active = $derived(route.page === 'room' || route.page === 'floorplan' ? 'home' : route.page);
  const items = $derived(navItems(d));
  const secLevel = $derived(securityLevel(d.alarms));
  const secName = $derived(alarmNavLabel(d.alarms));
  let row: HTMLDivElement | undefined = $state();
  let edges = $state({ start: false, end: false });
  let scrolls = $state(false);   // true only when the items do not fit and the row has to scroll
  const update = () => { if (row) { edges = scrollEdges(row.scrollLeft, row.clientWidth, row.scrollWidth); scrolls = rowOverflows(row.clientWidth, row.scrollWidth - (row.querySelector<HTMLElement>('.endpad')?.offsetWidth ?? 0)); } };
  function reveal(smooth: boolean) {
    const el = row?.querySelector<HTMLElement>('.bi.active');
    if (!row || !el) return;
    const left = scrollTargetFor(el.offsetLeft, el.offsetWidth, row.clientWidth, row.scrollLeft, row.scrollWidth);
    if (left !== Math.round(row.scrollLeft)) row.scrollTo({ left, behavior: smooth && !ui.lowPower ? 'smooth' : 'auto' });
  }
  onMount(() => {
    update(); reveal(false);
    const ro = new ResizeObserver(() => { update(); });
    if (row) ro.observe(row);
    return () => ro.disconnect();
  });
  $effect(() => { void active; void items.length; void tick().then(() => { reveal(true); update(); }); });
</script>
<nav class="bnav glass" aria-label="Pages">
  <div class="row" bind:this={row} class:fs={edges.start} class:fe={edges.end} onscroll={update}>
    {#each items as it (it.page)}
      <button class="bi" class:active={active === it.page} aria-current={active === it.page ? 'page' : undefined} aria-label={it.page === 'security' ? secName : undefined} onclick={() => store.go({ page: it.page })}>
        <span class="ic"><Icon name={it.icon} />{#if it.page === 'security' && secLevel !== 'none'}<i class="secdot {secLevel}" data-testid="security-dot" aria-hidden="true"></i>{/if}</span>
        <span class="bl">{it.label}</span>
      </button>
    {/each}
    {#if scrolls}<span class="endpad" aria-hidden="true"></span>{/if}
  </div>
</nav>
<style>
  .bnav { position: absolute; left: calc(var(--sa-l) + 8px); right: calc(var(--sa-r) + 8px); bottom: calc(var(--sa-b) + 8px); z-index: 30; border-radius: 30px; overflow: hidden; }
  /* One row like a normal tab bar: items are flex: 1 0 64px, so when they fit they share the bar evenly (no empty tail); when they do not, they keep 64 px and the row scrolls. */
  .row { display: flex; gap: 2px; padding: 4px; overflow-x: auto; overflow-y: hidden; scroll-snap-type: x proximity; scroll-padding: 0 28px; overscroll-behavior-x: contain; -webkit-overflow-scrolling: touch; scrollbar-width: none; touch-action: pan-x; --fl: 0px; --fr: 0px;
    -webkit-mask-image: linear-gradient(90deg, transparent, #000 var(--fl), #000 calc(100% - var(--fr)), transparent); mask-image: linear-gradient(90deg, transparent, #000 var(--fl), #000 calc(100% - var(--fr)), transparent); }
  .row::-webkit-scrollbar { display: none; }
  .row.fs { --fl: 26px; } .row.fe { --fr: 26px; }
  .bi { position: relative; flex: 1 0 64px; min-height: 56px; display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 2px; border: 0; border-radius: 26px; background: none; color: var(--muted); cursor: pointer; padding: 0 6px; scroll-snap-align: center; transition: transform .22s var(--spring), background-color .2s; }
  .bi:active { background: var(--glass-2); transform: scale(.96); }
  .bi.active { color: var(--ink); background: var(--glass-sheen), var(--glass-3); box-shadow: inset 0 1px 0 var(--glass-hi), inset 0 0 0 1px var(--glass-edge), 0 6px 16px rgba(0,0,0,.18); }
  .bi.active .ic { color: var(--accent-hover); }
  .ic { position: relative; display: grid; place-items: center; }
  .bl { font-size: 12px; line-height: 1.1; white-space: nowrap; }
  .bi.active .bl { font-weight: 600; }
  .secdot { position: absolute; top: -2px; right: -5px; }
  /* Safari on iPhone and iPad floats its own round buttons over the bottom right corner; only when the row scrolls does it get room at its end, so the last item can scroll out from under them. */
  .endpad { flex: none; width: 0; }
  :global(html.ios) .endpad { width: 60px; }
  @media (orientation: landscape) and (max-height: 520px) { .bi { min-height: 48px; flex-direction: row; gap: 8px; justify-content: center; flex-basis: 120px; } .bl { font-size: 14px; } .bnav { bottom: calc(var(--sa-b) + 4px); } }
</style>
