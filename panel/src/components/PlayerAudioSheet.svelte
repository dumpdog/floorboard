<script lang="ts">
  // Sound settings of a speaker (STATE-BUS 1.24): sliders, then level choices, then switches. Opened with the Sound button of its card.
  import Slider from './Slider.svelte';
  import Switch from './Switch.svelte';
  import { store } from '../lib/store.svelte';
  import { formatAudioValue, fromFraction, keyStep, optionLabel, toFraction } from '../lib/player-audio';

  let { player }: { player: string } = $props();
  const p = $derived(store.data.players.find((x) => x.id === player));
  const all = $derived(p?.audio ?? []);
  const off = $derived(!store.online || !p?.online);
  const of = (type: string) => all.filter((s) => s.type === type);
</script>

<div class="snd" data-testid="player-audio">
  {#each of('number') as s (s.key)}
    <div class="num" data-testid="audio-{s.key}">
      <span class="nm">{s.label}</span><span class="val">{formatAudioValue(s)}</span>
      <Slider value={toFraction(s, Number(s.value))} label={s.label} valueText={formatAudioValue(s)} step={keyStep(s)} disabled={off} onchange={(v, fin) => store.setPlayerAudio(player, s.key, fromFraction(s, v), fin)} />
    </div>
  {/each}
  {#each of('select') as s (s.key)}
    <div class="sel" data-testid="audio-{s.key}">
      <span class="nm">{s.label}</span>
      <div class="seg" role="group" aria-label={s.label}>
        {#each s.options ?? [] as o (o)}<button class="chip" class:active={s.value === o} aria-pressed={s.value === o} disabled={off} onclick={() => store.setPlayerAudio(player, s.key, o)}>{optionLabel(o)}</button>{/each}
      </div>
    </div>
  {/each}
  {#each of('bool') as s (s.key)}
    <div class="tog" data-testid="audio-{s.key}"><span class="nm">{s.label}</span><Switch checked={s.value === true} label={s.label} disabled={off} onchange={() => store.setPlayerAudio(player, s.key, s.value !== true)} /></div>
  {/each}
  {#if all.length === 0}<div class="hint">This speaker reports no sound settings right now.</div>{/if}
</div>

<style>
  .snd { display: flex; flex-direction: column; gap: var(--s3); width: min(480px, 100%); min-width: min(420px, 100%); }
  .num { display: grid; grid-template-columns: minmax(0, 1fr) auto; align-items: center; }
  .num :global(.slider) { grid-column: 1 / -1; min-width: 0; margin: 0; }
  .nm { min-width: 0; font-size: 17px; }
  .val { min-width: 48px; padding: 4px 10px; border-radius: 14px; background: var(--input); text-align: center; font-variant-numeric: tabular-nums; }
  .sel { display: flex; flex-direction: column; gap: var(--s2); }
  .tog { display: flex; align-items: center; justify-content: space-between; gap: var(--s3); min-height: 52px; border-top: 1px solid var(--hairline); }
</style>
