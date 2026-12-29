<script lang="ts">
  // Fan, preset and swing modes of a thermostat (STATE-BUS v1.20): one labelled row of chips per kind the thermostat has.
  import { store } from '../lib/store.svelte';
  import { climateExtras, modeLabel } from '../lib/model';
  import type { Thermostat } from '../lib/protocol';
  let { t, id }: { t: Thermostat; id?: string } = $props();
  const off = $derived(!t.online || !store.online);
  function pick(kind: 'fan' | 'preset' | 'swing', mode: string) {
    if (kind === 'fan') store.setClimateFanMode(t.id, mode);
    else if (kind === 'preset') store.setClimatePreset(t.id, mode);
    else store.setClimateSwing(t.id, mode);
  }
</script>
<div class="more" {id} data-testid="climate-more">
  {#each climateExtras(t) as g (g.kind)}
    <div class="g">
      <span class="l">{g.label}</span>
      <div class="seg" role="group" aria-label="{t.name} {g.label.toLowerCase()}">
        {#each g.modes as m (m)}<button class="chip" class:active={g.mode === m} aria-pressed={g.mode === m} disabled={off} onclick={() => pick(g.kind, m)}>{modeLabel(m)}</button>{/each}
      </div>
    </div>
  {/each}
</div>
<style>
  .more { width: 100%; display: flex; flex-direction: column; gap: var(--s3); padding-top: var(--s3); }
  .g { display: flex; flex-direction: column; gap: 6px; }
  .l { font-size: 12px; color: var(--muted); }
  .chip { min-width: 44px; padding: 0 14px; justify-content: center; }
</style>
