<script lang="ts">
  // The favourite quick actions as a row of glass chips: tap runs the action or, for locks, shades and thermostats, opens the controls. In the tablet bars the row scrolls sideways; on phones it wraps under the weather card.
  import Icon from './Icon.svelte';
  import { store } from '../lib/store.svelte';
  import { favourites } from '../lib/favourites.svelte';
  import { favKey, resolveFavourites, type ResolvedFavourite } from '../lib/favourites';
  let { wrap = false }: { wrap?: boolean } = $props();
  const items = $derived(resolveFavourites(favourites.list, store.data));
  /** The running or finished whole-house action this chip started: its text replaces the label, so a door that did not lock is never silent. */
  const group = (f: ResolvedFavourite) => (f.fav.k === 'house' && store.group?.key === 'all' && store.group.action === f.fav.action ? store.group : null);
  const label = (f: ResolvedFavourite) => group(f)?.text || (f.fav.k === 'scene' && store.armedScene === f.fav.id ? 'Tap again to confirm' : f.label);
  const blocked = (f: ResolvedFavourite) => f.tap !== 'popup' && (!store.online || !f.online || (f.fav.k === 'house' && !!store.group?.busy));
</script>
{#if items.length > 0}
  <div class="fav" class:wrap role="group" aria-label="Favourites" data-testid="favourites">
    {#each items as f (favKey(f.fav))}
      <button class="fchip {group(f)?.bad ? 'bad' : f.tone ?? ''}" class:on={f.active} class:dim={!f.online} title={label(f)} data-fav={f.fav.k} disabled={blocked(f)} aria-pressed={f.tap === 'toggle' ? f.active : undefined} aria-haspopup={f.tap === 'popup' ? 'dialog' : undefined} aria-busy={group(f)?.busy} onclick={() => favourites.run(f.fav)}>
        <Icon name={f.icon} size="sm" /><span class="ft"><span class="fl" aria-live="polite">{label(f)}</span>{#if f.state}<span class="fs">{f.state}</span>{/if}</span>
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
  .fchip:disabled, .fchip.dim { opacity: .5; }
  .fchip.warn { --tone: var(--warn); } .fchip.bad { --tone: var(--danger); }
  .fchip.warn .fs, .fchip.bad .fs, .fchip.warn :global(.icon), .fchip.bad :global(.icon) { color: var(--tone); }
  .ft { min-width: 0; display: flex; flex-direction: column; text-align: left; line-height: 1.2; }
  .fs { font-size: 12px; color: var(--muted); font-variant-numeric: tabular-nums; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .fl { min-width: 0; font-size: 15px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
</style>
