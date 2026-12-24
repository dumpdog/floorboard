<script lang="ts">
  // The fan counterpart of LightPill: a vertical speed slider (stepped when the fan has discrete speeds), its state, power and name.
  import Icon from '../components/Icon.svelte';
  import VSlider from '../components/VSlider.svelte';
  import OnOffPill from './OnOffPill.svelte';
  import { store } from '../lib/store.svelte';
  import { fanSpeedStep, fanSpeedSteps, fanStateText } from '../lib/model';
  import type { Fan } from '../lib/protocol';
  let { fan, name = fan.name }: { fan: Fan; name?: string } = $props();
  const dis = $derived(!fan.online || !store.online);
  const steps = $derived(fanSpeedSteps(fan));
  const value = $derived(!fan.on ? 0 : steps.length === 0 ? fan.percentage / 100 : (steps.findIndex((s) => s.pct === fanSpeedStep(fan)?.pct) + 1) / steps.length);
  /** Slider position to percent: a stepped fan gets the exact percentage of the step. */
  const pct = (v: number) => (steps.length === 0 ? Math.round(v * 100) : (steps[Math.round(v * steps.length) - 1]?.pct ?? 0));
</script>
<div class="fanpill" data-testid="fan-pill" role="group" aria-label="{fan.name} fan">
  {#if fan.canSpeed}
    <VSlider {value} accent steps={steps.length} valueText={fanStateText(fan)} label="{fan.name} speed" disabled={dis} onchange={(v, fin) => store.setFanSpeed(fan.id, pct(v), fin)} />
  {:else}
    <OnOffPill on={fan.on && fan.online} label="{fan.name} fan power" disabled={dis} onclick={() => store.toggleFan(fan.id)} />
  {/if}
  <div class="pc">{fanStateText(fan)}</div>
  <button class="round" class:on={fan.on} aria-pressed={fan.on} aria-label="{fan.name} fan on" disabled={dis} onclick={() => store.toggleFan(fan.id)}><Icon name="fan" /></button>
  <div class="nm" title={fan.name}>{name}</div>
</div>
<style>
  .fanpill { display: flex; flex-direction: column; align-items: center; gap: 6px; width: 96px; }
  .pc { font-size: 13px; color: var(--muted); font-variant-numeric: tabular-nums; }
  .nm { font-size: 13px; text-align: center; line-height: 1.15; max-height: 30px; overflow: hidden; width: 100%; }
  .round:disabled { opacity: .45; }
</style>
