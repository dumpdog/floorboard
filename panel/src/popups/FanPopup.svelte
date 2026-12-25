<script lang="ts">
  // A fan and, when it has one, its light card under it, in the same form as the light popup; presets, oscillation and direction below.
  import FanPill from './FanPill.svelte';
  import LightPill from './LightPill.svelte';
  import { store } from '../lib/store.svelte';
  import { fanLight, modeLabel } from '../lib/model';
  let { id, lightId = null }: { id: number; lightId?: number | null } = $props();
  const fan = $derived(store.data.fans.find((x) => x.id === id));
  const light = $derived(fan ? fanLight(store.data, { roomId: fan.roomId, lightId: lightId ?? fan.lightId }) : undefined);
  const dis = $derived(!fan?.online || !store.online);
</script>
{#if fan}
  <!-- not "fp": that class is the floor plan stage, which has its own Studio background -->
  <div class="fanpop" data-testid="fan-popup">
    <div class="fanpills">
      <FanPill {fan} name="Fan" />
      {#if light}<LightPill l={light} name={light.name === fan.name ? 'Light' : light.name} />{/if}
    </div>
    {#if fan.presetModes.length > 0}
      <div class="seg" role="group" aria-label="{fan.name} preset">
        {#each fan.presetModes as p (p)}<button class="chip" class:active={fan.presetMode === p} aria-pressed={fan.presetMode === p} disabled={dis} onclick={() => store.setFanPreset(fan.id, p)}>{modeLabel(p)}</button>{/each}
      </div>
    {/if}
    {#if fan.oscillating !== null || fan.direction !== null}
      <div class="seg">
        {#if fan.oscillating !== null}<button class="chip" class:active={fan.oscillating} aria-pressed={fan.oscillating} disabled={dis} onclick={() => store.setFanOscillate(fan.id, !fan.oscillating)}>Oscillate</button>{/if}
        {#if fan.direction !== null}
          {#each ['forward', 'reverse'] as const as dir (dir)}<button class="chip" class:active={fan.direction === dir} aria-pressed={fan.direction === dir} disabled={dis} onclick={() => store.setFanDirection(fan.id, dir)}>{modeLabel(dir)}</button>{/each}
        {/if}
      </div>
    {/if}
  </div>
{:else}<div class="empty">This fan is gone.</div>{/if}
<style>
  .fanpop { display: grid; justify-items: center; gap: var(--s4); min-width: 220px; max-width: 380px; margin: 0 auto; }
  .fanpills { display: flex; flex-direction: column; align-items: center; gap: var(--s4); width: min(340px, 80vw); max-width: 100%; }
  .fanpills :global(.lp) { align-self: stretch; }
  .seg { justify-content: center; }
</style>
