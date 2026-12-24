<script lang="ts">
  // One fan: status and power, then its speeds (Off plus the steps, or a slider when continuous). The popup has its own form (popups/FanPill.svelte).
  import Icon from './Icon.svelte';
  import Slider from './Slider.svelte';
  import { store } from '../lib/store.svelte';
  import { fanSpeedStep, fanSpeedSteps, fanStateText } from '../lib/model';
  import type { Fan } from '../lib/protocol';
  let { fan }: { fan: Fan } = $props();
  const dis = $derived(!fan.online || !store.online);
  const steps = $derived(fanSpeedSteps(fan));
  const active = $derived(fanSpeedStep(fan)?.pct);
</script>
<div class="fc" data-testid="fan-control" role="group" aria-label="{fan.name} fan">
  <div class="hd">
    <Icon name="fan" />
    <span class="tx"><span class="nm" title={fan.name}>{fan.name}</span><span class="st">{fanStateText(fan)}</span></span>
    <button class="round" class:on={fan.on} aria-pressed={fan.on} aria-label="{fan.name} fan power" disabled={dis} onclick={() => store.toggleFan(fan.id)}><Icon name="power" /></button>
  </div>
  {#if steps.length > 0}
    <div class="speeds" role="group" aria-label="{fan.name} speed">
      <button class="chip" class:active={!fan.on} aria-pressed={!fan.on} disabled={dis} onclick={() => store.fanPower(fan.id, false)}>Off</button>
      {#each steps as s (s.pct)}
        <button class="chip" class:active={active === s.pct} aria-pressed={active === s.pct} disabled={dis} onclick={() => store.setFanSpeed(fan.id, s.pct, true)}>{s.label}</button>
      {/each}
    </div>
  {:else if fan.canSpeed}
    <div class="sl"><Slider value={fan.on ? fan.percentage / 100 : 0} label="{fan.name} speed" disabled={dis} onchange={(v, fin) => store.setFanSpeed(fan.id, Math.round(v * 100), fin)} /></div>
  {/if}
</div>
<style>
  .fc { display: flex; flex-direction: column; gap: var(--s2); min-width: 0; }
  .hd { display: flex; align-items: center; gap: var(--s3); min-height: 48px; }
  .tx { flex: 1; min-width: 0; display: flex; flex-direction: column; line-height: 1.2; }
  .nm { font-size: 15px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .st { font-size: 13px; color: var(--muted); font-variant-numeric: tabular-nums; }
  .round { flex: none; width: 48px; height: 48px; }
  .round:disabled { opacity: .45; }
  .speeds { display: flex; gap: 4px; }
  .speeds .chip { flex: 1 1 0; min-width: 0; min-height: 48px; padding: 0 4px; justify-content: center; }
  .sl { display: flex; }
</style>
