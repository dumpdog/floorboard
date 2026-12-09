<script lang="ts">
  // Navigation bar of the "Top bar" and "Bottom bar" tablet layouts: pages, the favourite quick actions and the round Scenes and Status buttons.
  import Icon from './Icon.svelte';
  import EdgeButtons from './EdgeButtons.svelte';
  import FavouritesRow from './FavouritesRow.svelte';
  import { store } from '../lib/store.svelte';
  import { securityLevel } from '../lib/security';
  import { navItems } from '../lib/nav';
  let { pos }: { pos: 'top' | 'bottom' } = $props();
  const d = $derived(store.data);
  const route = $derived(store.route);
  const active = $derived(route.page === 'room' || route.page === 'floorplan' ? 'home' : route.page);
  const items = $derived(navItems(d));
  const secLevel = $derived(securityLevel(d.alarms));
  const time = $derived(new Date(store.tick).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit', hour12: false }));
</script>
<header class="tbar glass" class:bottom={pos === 'bottom'} data-testid="tablet-bar" data-pos={pos}>
  {#if pos === 'top'}<div class="tclock" aria-label="Time">{time}</div>{/if}
  <nav class="tnav" aria-label="Pages">
    {#each items as it (it.page)}
      <button class="ti" class:active={active === it.page} aria-current={active === it.page ? 'page' : undefined} aria-label={it.label} onclick={() => store.go({ page: it.page })}>
        <span class="ic"><Icon name={it.icon} />{#if it.page === 'security' && secLevel !== 'none'}<i class="secdot {secLevel}" data-testid="security-dot" aria-label="Alarm {secLevel === 'triggered' ? 'triggered' : secLevel === 'armed' ? 'armed' : 'changing'}"></i>{/if}</span>
        <span class="tl">{it.label}</span>
      </button>
    {/each}
  </nav>
  <span class="sep" aria-hidden="true"></span>
  <div class="tfav"><FavouritesRow /></div>
  <EdgeButtons />
</header>
<style>
  .tbar { flex: none; display: flex; align-items: center; gap: 10px; margin: calc(env(safe-area-inset-top, 0px) + 10px) 12px 0; padding: 6px 8px 6px 18px; border-radius: 36px; position: relative; z-index: 25; min-height: 68px; }
  .tbar.bottom { margin: 0 12px calc(env(safe-area-inset-bottom, 0px) + 10px); padding-left: 8px; }
  .tclock { flex: none; font-size: 30px; font-weight: 200; font-variant-numeric: tabular-nums; letter-spacing: 1px; padding-right: 6px; }
  .tnav { flex: none; display: flex; gap: 4px; }
  .ti { position: relative; display: flex; align-items: center; gap: 8px; min-height: 52px; padding: 0 18px 0 14px; border: 0; border-radius: 26px; background: none; color: var(--muted); font-size: 16px; cursor: pointer; transition: transform .2s var(--spring), background-color .15s; }
  .ti:active { background: var(--glass-2); transform: scale(.96); }
  .ti.active { color: var(--ink); font-weight: 600; background: var(--glass-sheen), var(--glass-3); box-shadow: inset 0 1px 0 var(--glass-hi), inset 0 0 0 1px var(--glass-edge), 0 6px 16px rgba(0,0,0,.18); }
  .ti.active .ic { color: var(--accent-hover); }
  .ic { position: relative; display: grid; place-items: center; }
  .secdot { position: absolute; top: -3px; right: -5px; }
  .sep { flex: none; width: 1px; align-self: stretch; margin: 12px 2px; background: var(--hairline); }
  .tfav { flex: 1 1 0; min-width: 0; display: flex; }
  .tbar :global(.edge) { position: static; flex-direction: row; gap: 8px; flex: none; }
  .tbar :global(.round) { width: 48px; height: 48px; }
  /* narrower windows: only the active page keeps its label */
  @media (max-width: 1100px) { .ti:not(.active) .tl { display: none; } .ti:not(.active) { padding: 0 14px; } }
  /* Safari on iPad draws its own round buttons over the bottom right corner: keep the bar's last buttons clear of them */
  :global(html.ios) .tbar.bottom { padding-right: 88px; }
</style>
