<script lang="ts">
  import Icon from '../components/Icon.svelte';
  import VSlider from '../components/VSlider.svelte';
  import OnOffPill from './OnOffPill.svelte';
  import { store } from '../lib/store.svelte';
  import type { Light } from '../lib/protocol';
  let { l, name = l.name }: { l: Light; name?: string } = $props();
  const dis = $derived(!l.online || !store.online);
</script>
<div class="lp">
  {#if l.dimmable === false}
    <OnOffPill on={l.on && l.online} warm label="{l.name} power" disabled={dis} onclick={() => store.toggleLight(l.id)} />
  {:else}
    <VSlider value={l.on ? l.level : 0} warm label="{l.name} level" disabled={dis} onchange={(v, fin) => store.setLight(l.id, v, fin)} />
  {/if}
  <div class="pc">{l.online ? (l.on ? (l.dimmable === false ? 'On' : Math.round(l.level * 100) + '%') : 'Off') : 'Offline'}</div>
  <button class="round" class:on={l.on} aria-pressed={l.on} aria-label="{l.name} on" disabled={dis} onclick={() => store.toggleLight(l.id)}><Icon name="bulb" /></button>
  <div class="nm" title={l.name}>{name}</div>
</div>
<style>
  .lp { display: flex; flex-direction: column; align-items: center; gap: 6px; width: 96px; }
  .pc { font-size: 13px; color: var(--muted); font-variant-numeric: tabular-nums; }
  .nm { font-size: 13px; text-align: center; line-height: 1.15; max-height: 30px; overflow: hidden; width: 100%; }
  .round:disabled { opacity: .45; }
</style>
