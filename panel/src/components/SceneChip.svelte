<script lang="ts">
  // One scene, script or button as a chip. An action that needs confirmation asks for a second tap; a running script shows a spinner.
  import Icon from './Icon.svelte';
  import { store } from '../lib/store.svelte';
  import { favourites } from '../lib/favourites.svelte';
  import { sceneLastRun } from '../lib/actions';
  import { longpress } from '../lib/longpress';
  import type { Scene } from '../lib/protocol';
  /** `pin`: hold (or Shift+F10) adds or removes the favourite. `onrun`: called when the tap ran the action. */
  let { s, pin = false, onrun }: { s: Scene; pin?: boolean; onrun?: () => void } = $props();
  const armed = $derived(store.armedScene === s.id);
  const fav = $derived(pin && favourites.has({ k: 'scene', id: s.id }));
  /** When a scene that is not active last ran; follows the store's clock. */
  const lastRun = $derived(s.type === 'scene' && !s.active && !s.running && !armed ? sceneLastRun(s.lastTriggered, store.tick) : '');
  function toggleFav() { if (pin) favourites.toggle({ k: 'scene', id: s.id }); }
  function key(e: KeyboardEvent) { if (pin && (e.key === 'ContextMenu' || (e.key === 'F10' && e.shiftKey))) { e.preventDefault(); toggleFav(); } }
</script>
{#snippet body()}
  {#if s.running}<span class="spin" aria-hidden="true"></span>{:else}<Icon name={armed ? 'alert' : fav ? 'heart' : 'scene'} size="sm" />{/if}
  <span aria-live="polite">{armed ? 'Tap again to confirm' : s.name}{#if s.running}<span class="sr-only">, running</span>{/if}</span>
  {#if lastRun}<span class="meta"><span class="sr-only">{', last run '}</span>{lastRun}</span>{/if}
{/snippet}
{#if pin}
  <button class="chip" class:active={s.active || s.running} class:armed disabled={!store.online} aria-label={armed ? s.name + ', tap again to confirm' : undefined} use:longpress={toggleFav} onkeydown={key} onclick={() => { if (store.tapScene(s.id)) onrun?.(); }}>{@render body()}</button>
{:else}
  <button class="chip" class:active={s.active || s.running} class:armed disabled={!store.online} aria-label={armed ? s.name + ', tap again to confirm' : undefined} onclick={() => { if (store.tapScene(s.id)) onrun?.(); }}>{@render body()}</button>
{/if}
<style>
  .chip { max-width: 100%; min-width: 0; overflow-wrap: anywhere; }
  .meta { flex: none; font-size: 12px; color: var(--muted); white-space: nowrap; }
  .armed { background: var(--warn-soft); box-shadow: inset 0 0 0 1.5px var(--warn); }
  .spin { flex: none; width: 16px; height: 16px; border-radius: 50%; border: 2px solid var(--glass-edge); border-top-color: var(--accent); animation: spin 1s linear infinite; }
  @keyframes spin { to { transform: rotate(360deg); } }
  @media (prefers-reduced-motion: reduce) { .spin { animation: none; } }
</style>
