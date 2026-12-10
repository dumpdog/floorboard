<script lang="ts">
  // Header of the bottom-nav layouts: the page title (a Rooms | Plan switch on Home) and the round Scenes / Status buttons.
  import EdgeButtons from './EdgeButtons.svelte';
  import { store } from '../lib/store.svelte';
  import { ui } from '../lib/ui.svelte';

  /** In the app the tab bar and toolbar are the app's: only the Rooms | Plan switch of Home stays. */
  let { switchOnly = false }: { switchOnly?: boolean } = $props();
  const page = $derived(store.route.page);
  const home = $derived(page === 'home' || page === 'room' || page === 'floorplan');
  const TITLES: Record<string, string> = { devices: 'House', media: 'Media', climate: 'Climate', security: 'Security', status: 'Status' };
</script>
<header class="pbar" class:so={switchOnly}>
  {#if home}
    <div class="vs" role="tablist" aria-label="Home view">
      <button class="vsb" role="tab" aria-selected={ui.homeView === 'rooms'} class:active={ui.homeView === 'rooms'} onclick={() => ui.setHomeView('rooms')}>Rooms</button>
      <button class="vsb" role="tab" aria-selected={ui.homeView === 'plan'} class:active={ui.homeView === 'plan'} onclick={() => ui.setHomeView('plan')}>Plan</button>
    </div>
  {:else}
    <h1>{TITLES[page] ?? ''}</h1>
  {/if}
  {#if !switchOnly}<EdgeButtons />{/if}
</header>
<style>
  .pbar { flex: none; display: flex; align-items: center; justify-content: space-between; gap: 12px; min-height: 60px; padding: 8px 12px 6px 16px; position: relative; z-index: 20; }
  .pbar.so { min-height: 0; padding-bottom: 4px; }
  h1 { font-size: 26px; font-weight: 400; min-width: 0; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .vs { display: flex; padding: 3px; border-radius: 26px; background: var(--glass-sheen), var(--glass-1); box-shadow: inset 0 1px 0 var(--glass-hi), inset 0 0 0 1px var(--glass-edge); }
  .vsb { min-width: 84px; min-height: 44px; padding: 0 18px; border: 0; border-radius: 22px; background: none; color: var(--muted); font-size: 16px; cursor: pointer; }
  .vsb.active { color: var(--ink); background: var(--glass-sheen), var(--glass-3); box-shadow: inset 0 1px 0 var(--glass-hi), inset 0 0 0 1px var(--glass-edge); font-weight: 600; }
  @media (orientation: landscape) and (max-height: 520px) { .pbar { min-height: 52px; padding-top: 4px; } h1 { font-size: 22px; } }
</style>
