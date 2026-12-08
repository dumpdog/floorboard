<script lang="ts">
  import LightPill from './LightPill.svelte';
  import { store } from '../lib/store.svelte';
  let { id }: { id: number } = $props();
  const l = $derived(store.data.lights.find((x) => x.id === id));
</script>
{#if l}<div class="one"><LightPill {l} /></div>{:else}<div class="empty">This light is gone.</div>{/if}
<style>.one { display: grid; place-items: center; min-width: 220px; padding: 0 var(--s4); }</style>
