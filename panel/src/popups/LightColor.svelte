<script lang="ts">
  // White, colour and effects of one light. Setting any of them in Home Assistant switches the light on, so all controls wait until it is on.
  import Slider from '../components/Slider.svelte';
  import { store } from '../lib/store.svelte';
  import type { Light } from '../lib/protocol';
  import { COLOR_SWATCHES, colorTabs, defaultTab, fractionToKelvin, hsToCss, kelvinRange, kelvinToCss, kelvinToFraction, sameHs, sameKelvin, TAB_LABEL, whitePresets, type ColorTab } from '../lib/light-color';
  let { l }: { l: Light } = $props();
  const tabs = $derived(colorTabs(l));
  let picked = $state<ColorTab | null>(null);
  const tab = $derived(picked && tabs.includes(picked) ? picked : defaultTab(l));
  const usable = $derived(l.online && store.online);
  const dis = $derived(!usable || !l.on);

  const range = $derived(kelvinRange(l));
  const kelvinTrack = $derived('linear-gradient(90deg, ' + [0, .25, .5, .75, 1].map((f) => kelvinToCss(range[0] + f * (range[1] - range[0]))).join(', ') + ')');
  const kelvinText = $derived(l.on && l.kelvin ? l.kelvin + ' K' : '–');

  /** The last clear colour: white has no hue, so without it the hue slider would jump and moving it would change nothing. */
  let last = $state<[number, number]>([30, 100]);
  $effect(() => { if (l.hs && l.hs[1] >= 5) last = [l.hs[0], l.hs[1]]; });
  const sat = $derived(l.hs ? l.hs[1] : last[1]);
  const hue = $derived(l.hs && l.hs[1] >= 5 ? l.hs[0] : last[0]);
  const HUES = 'linear-gradient(90deg, ' + [0, 60, 120, 180, 240, 300, 360].map((h) => hsToCss([h, 100])).join(', ') + ')';
  const satTrack = $derived('linear-gradient(90deg, #fff, ' + hsToCss([hue, 100]) + ')');
  // 359, not 360: the light reports 360 back as 0 and the thumb would jump to the other end
  const setHue = (f: number, fin: boolean) => store.setLightHs(l.id, [Math.round(f * 359), sat >= 5 ? sat : last[1]], fin);
  const setSat = (f: number, fin: boolean) => store.setLightHs(l.id, [hue, Math.round(f * 100)], fin);
</script>
<div class="lc" data-testid="light-color">
  <div class="seg tabs" role="group" aria-label="{l.name} colour controls">
    {#each tabs as t (t)}<button class="chip" class:active={tab === t} aria-pressed={tab === t} onclick={() => (picked = t)}>{TAB_LABEL[t]}</button>{/each}
  </div>
  {#if usable && !l.on}<p class="hint">Turn on to adjust colour</p>{/if}
  {#if tab === 'white'}
    <div class="cap"><span>Temperature</span><span class="val" data-testid="kelvin">{kelvinText}</span></div>
    <div class="grad" style="--track: {kelvinTrack}">
      <Slider thick value={l.kelvin ? kelvinToFraction(l.kelvin, range) : 0.5} valueText={kelvinText} label="{l.name} colour temperature" disabled={dis} onchange={(v, fin) => store.setLightKelvin(l.id, fractionToKelvin(v, range), fin)} />
    </div>
    <div class="swatches whites">
      {#each whitePresets(l) as p (p.kelvin)}
        {@const act = l.on && sameKelvin(l.kelvin, p.kelvin)}
        <button class="sw" class:active={act} aria-pressed={act} disabled={dis} onclick={() => store.setLightKelvin(l.id, p.kelvin, true)}><i style="background: {kelvinToCss(p.kelvin)}"></i>{p.name}</button>
      {/each}
    </div>
  {:else if tab === 'colour'}
    <div class="cap"><span>Hue</span><i class="preview" class:none={!l.on} data-testid="color-preview" style="background: {hsToCss([hue, sat])}"></i></div>
    <div class="grad" style="--track: {HUES}"><Slider thick value={Math.min(1, hue / 359)} valueText="{Math.round(hue)}°" label="{l.name} hue" disabled={dis} onchange={setHue} /></div>
    <div class="cap"><span>Saturation</span><span class="val">{Math.round(sat)}%</span></div>
    <div class="grad" style="--track: {satTrack}"><Slider thick value={sat / 100} label="{l.name} saturation" disabled={dis} onchange={setSat} /></div>
    <div class="swatches">
      {#each COLOR_SWATCHES as c (c.name)}
        {@const act = l.on && !l.kelvin && sameHs(l.hs, c.hs)}
        <button class="sw" class:active={act} aria-pressed={act} disabled={dis} onclick={() => store.setLightHs(l.id, [...c.hs], true)}><i style="background: {hsToCss(c.hs)}"></i>{c.name}</button>
      {/each}
    </div>
  {:else}
    <div class="fx">
      {#each l.effects ?? [] as e}<button class="chip" class:active={l.on && l.effect === e} aria-pressed={l.on && l.effect === e} disabled={dis} onclick={() => store.setLightEffect(l.id, e)}>{e}</button>{/each}
    </div>
  {/if}
</div>
<style>
  .lc { display: flex; flex-direction: column; gap: var(--s2); width: 100%; min-width: 0; }
  .tabs { flex-wrap: nowrap; }
  .tabs .chip { flex: 1; justify-content: center; padding: 0 8px; }
  .hint { margin: 0; font-size: 14px; color: var(--muted); text-align: center; }
  .cap { display: flex; align-items: center; justify-content: space-between; min-height: 24px; padding: 0 4px; font-size: 14px; color: var(--muted); }
  .val { color: var(--ink); font-variant-numeric: tabular-nums; }
  .preview { width: 22px; height: 22px; border-radius: 50%; box-shadow: inset 0 0 0 1px var(--hairline); }
  .preview.none { opacity: .4; }
  .lc .grad :global(.slider.thick .rail-bar) { background: var(--track); }
  .lc .grad :global(.slider.thick .fill) { display: none; }
  .lc .grad :global(.slider.thick .thumb) { background: transparent; border: 4px solid #fff; box-sizing: border-box; box-shadow: 0 0 0 1px rgba(0,0,0,.35), inset 0 0 0 1px rgba(0,0,0,.25); }
  .swatches { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 4px; }
  .swatches.whites { grid-template-columns: repeat(5, minmax(0, 1fr)); }
  .sw { display: flex; flex-direction: column; align-items: center; gap: 4px; min-width: 0; min-height: 60px; padding: 6px 2px; border: 0; border-radius: 12px; background: none; color: var(--ink); font-size: 12px; cursor: pointer; }
  .sw i { width: 30px; height: 30px; border-radius: 50%; box-shadow: inset 0 0 0 1px var(--hairline); }
  .sw.active { background: var(--accent-soft); box-shadow: inset 0 0 0 1.5px var(--accent); }
  .sw:disabled { color: var(--disabled-fg); cursor: default; }
  .sw:disabled i { opacity: .4; }
  .fx { display: grid; grid-template-columns: repeat(auto-fill, minmax(130px, 1fr)); gap: var(--s2); max-height: 240px; overflow-y: auto; overscroll-behavior: contain; padding: 2px; }
  .fx .chip { justify-content: center; min-width: 0; padding: 4px 10px; overflow-wrap: anywhere; }
</style>
