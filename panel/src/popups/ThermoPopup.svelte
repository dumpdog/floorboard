<script lang="ts">
  import Dial from '../components/Dial.svelte';
  import ClimateMore from '../components/ClimateMore.svelte';
  import { climateExtras } from '../lib/model';
  import { store } from '../lib/store.svelte';
  let { id }: { id: number } = $props();
  const t = $derived(store.data.thermostats.find((x) => x.id === id));
</script>
{#if t}<div class="one"><Dial {t} />{#if climateExtras(t).length > 0}<ClimateMore {t} />{/if}</div>{:else}<div class="empty">This thermostat is gone.</div>{/if}
<style>.one { display: grid; grid-template-columns: minmax(0, 1fr); place-items: center; min-width: min(360px, 100%); }</style>
