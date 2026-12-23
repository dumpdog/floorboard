<script lang="ts">
  import Icon from '../components/Icon.svelte';
  import VSlider from '../components/VSlider.svelte';
  import { store } from '../lib/store.svelte';
  import type { Light } from '../lib/protocol';
  let { l }: { l: Light } = $props();
  const dis = $derived(!l.online || !store.online);
</script>
<div class="lp">
  {#if l.dimmable === false}
    <button class="onoff" class:on={l.on && l.online} role="switch" aria-checked={l.on} aria-label="{l.name} power" disabled={dis} onclick={() => store.toggleLight(l.id)}><span class="knob"><Icon name="power" /></span></button>
  {:else}
    <VSlider value={l.on ? l.level : 0} warm label="{l.name} level" disabled={dis} onchange={(v, fin) => store.setLight(l.id, v, fin)} />
  {/if}
  <div class="pc">{l.online ? (l.on ? (l.dimmable === false ? 'On' : Math.round(l.level * 100) + '%') : 'Off') : 'Offline'}</div>
  <button class="round" class:on={l.on} aria-pressed={l.on} aria-label="{l.name} on" disabled={dis} onclick={() => store.toggleLight(l.id)}><Icon name="bulb" /></button>
  <div class="nm" title={l.name}>{l.name}</div>
</div>
<style>
  .lp { display: flex; flex-direction: column; align-items: center; gap: 6px; width: 96px; }
  .pc { font-size: 13px; color: var(--muted); font-variant-numeric: tabular-nums; }
  .nm { font-size: 13px; text-align: center; line-height: 1.15; max-height: 30px; overflow: hidden; width: 100%; }
  .round:disabled { opacity: .45; }
  /* on/off lights: the same footprint as the dimmer, a tall two-position switch */
  .onoff { width: 76px; height: 220px; flex: none; padding: 8px; border: 0; border-radius: 38px; display: flex; flex-direction: column; justify-content: flex-end; cursor: pointer; color: var(--ink); background: var(--glass-sheen), var(--glass-2); box-shadow: inset 0 1px 0 var(--glass-hi), inset 0 0 0 1px var(--glass-edge); }
  .onoff.on { justify-content: flex-start; background: linear-gradient(180deg, #fff1d6, var(--warm)); }
  .knob { width: 60px; height: 100px; border-radius: 30px; display: grid; place-items: center; background: var(--glass-3); }
  .onoff.on .knob { background: #fff; color: #1b2024; }
  .onoff:disabled { opacity: .45; cursor: default; }
</style>
