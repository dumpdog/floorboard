<script lang="ts">
  import Icon from '../components/Icon.svelte';
  import LightPill from './LightPill.svelte';
  import LightColor from './LightColor.svelte';
  import { hasLightColor } from '../lib/light-color';
  import { store } from '../lib/store.svelte';
  import { favourites } from '../lib/favourites.svelte';
  let { id }: { id: number } = $props();
  const l = $derived(store.data.lights.find((x) => x.id === id));
  const fav = $derived(favourites.has({ k: 'light', id }));
</script>
{#if l}
  <div class="one"><LightPill {l} colorButton={false} />
    {#if hasLightColor(l)}<LightColor {l} />{/if}
    <button class="chip" class:active={fav} aria-pressed={fav} onclick={() => favourites.toggle({ k: 'light', id })}><Icon name="heart" size="sm" />{fav ? 'Favourite' : 'Add to favourites'}</button>
  </div>
{:else}<div class="empty">This light is gone.</div>{/if}
<style>.one { display: grid; grid-template-columns: minmax(0, 1fr); justify-items: center; gap: var(--s3); width: min(380px, 100%); min-width: min(300px, 80vw); margin: 0 auto; }
  .one :global(.lp) { justify-self: stretch; }</style>
