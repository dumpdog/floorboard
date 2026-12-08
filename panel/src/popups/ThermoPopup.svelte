<script lang="ts">
  import Dial from '../components/Dial.svelte';
  import { store } from '../lib/store.svelte';
  let { id }: { id: number } = $props();
  const t = $derived(store.data.thermostats.find((x) => x.id === id));
</script>
{#if t}<div class="one"><Dial {t} /></div>{:else}<div class="empty">This thermostat is gone.</div>{/if}
<style>.one { display: grid; place-items: center; min-width: 360px; }</style>
