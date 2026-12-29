<script lang="ts">
  // The favourite quick actions as a row of glass chips: tap runs the action. In the tablet bars the row scrolls sideways; on phones it wraps under the weather card.
  import Icon from './Icon.svelte';
  import { store } from '../lib/store.svelte';
  import { favourites } from '../lib/favourites.svelte';
  import { resolveFavourites } from '../lib/favourites';
  let { wrap = false }: { wrap?: boolean } = $props();
  const items = $derived(resolveFavourites(favourites.list, store.data));
</script>
{#if items.length > 0}
  <div class="fav" class:wrap role="group" aria-label="Favourites" data-testid="favourites">
    {#each items as f (f.fav.k + ':' + f.fav.id)}
      <button class="fchip" class:on={f.active} title={f.label} disabled={!store.online || !f.online} aria-pressed={f.fav.k === 'roomoff' ? undefined : f.active} onclick={() => favourites.run(f.fav)}>
        <Icon name={f.icon} size="sm" /><span class="fl" aria-live="polite">{f.fav.k === 'scene' && store.armedScene === f.fav.id ? 'Tap again to confirm' : f.label}</span>
      </button>
    {/each}
  </div>
{/if}
<style>
  .fav { display: flex; align-items: center; gap: 8px; min-width: 0; overflow-x: auto; overflow-y: hidden; scrollbar-width: none; overscroll-behavior-x: contain; -webkit-overflow-scrolling: touch; scroll-snap-type: x proximity; padding: 2px; }
  .fav::-webkit-scrollbar { display: none; }
  .fav.wrap { flex-wrap: wrap; overflow: visible; }
  .fchip { flex: none; display: inline-flex; align-items: center; gap: 8px; min-height: 48px; max-width: 200px; padding: 0 16px 0 14px; border: 0; border-radius: 24px; color: var(--ink); cursor: pointer; scroll-snap-align: start; background: var(--glass-sheen), var(--glass-2); box-shadow: inset 0 1px 0 var(--glass-hi), inset 0 0 0 1px var(--glass-edge); transition: transform .2s var(--spring), background-color .15s; }
  .fchip:active { transform: scale(.96); background: var(--glass-sheen), var(--glass-3); }
  .fchip.on { background: var(--accent-soft); box-shadow: inset 0 1px 0 var(--glass-hi), inset 0 0 0 1.5px var(--accent); }
  .fchip:disabled { opacity: .5; }
  .fl { min-width: 0; font-size: 15px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
</style>
