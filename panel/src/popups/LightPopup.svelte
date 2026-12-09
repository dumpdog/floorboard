<script lang="ts">
  import Icon from '../components/Icon.svelte';
  import LightPill from './LightPill.svelte';
  import { store } from '../lib/store.svelte';
  import { favourites } from '../lib/favourites.svelte';
  let { id }: { id: number } = $props();
  const l = $derived(store.data.lights.find((x) => x.id === id));
  const fav = $derived(favourites.has({ k: 'light', id }));
</script>
{#if l}
  <div class="one"><LightPill {l} />
    <button class="chip" class:active={fav} aria-pressed={fav} onclick={() => favourites.toggle({ k: 'light', id })}><Icon name="heart" size="sm" />{fav ? 'Favourite' : 'Add to favourites'}</button>
  </div>
{:else}<div class="empty">This light is gone.</div>{/if}
<style>.one { display: grid; justify-items: center; gap: var(--s3); min-width: 220px; padding: 0 var(--s4); }</style>
