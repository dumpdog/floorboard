<script lang="ts">
  // One light as a horizontal card: name, state and switch; a dimmable light has a full width brightness slider under them.
  // A light with colour, white temperature or effects also has a palette button that opens its popup.
  import Icon from '../components/Icon.svelte';
  import Slider from '../components/Slider.svelte';
  import Switch from '../components/Switch.svelte';
  import { store } from '../lib/store.svelte';
  import { ui } from '../lib/ui.svelte';
  import { hasLightColor, lightTintCss } from '../lib/light-color';
  import type { Light } from '../lib/protocol';
  let { l, name = l.name, colorButton = true }: { l: Light; name?: string; colorButton?: boolean } = $props();
  const dis = $derived(!l.online || !store.online);
  const on = $derived(l.on && l.online);
  const tint = $derived(lightTintCss(l));
</script>
<div class="lp" class:off={!l.online} data-testid="light-card">
  <div class="top">
    <span class="nm" title={l.name}>{name}</span>
    {#if colorButton && hasLightColor(l)}
      <button class="pal" aria-label="{l.name} colour" title="Colour" onclick={() => ui.open({ t: 'light', id: l.id })}><Icon name="palette" size="sm" />{#if tint}<i style="background: {tint}"></i>{/if}</button>
    {/if}
    <span class="pc">{l.online ? (l.on ? (l.dimmable === false ? 'On' : Math.round(l.level * 100) + '%') : 'Off') : 'Offline'}</span>
    <Switch checked={on} label="{l.name} power" disabled={dis} onchange={() => store.toggleLight(l.id)} />
  </div>
  {#if l.dimmable !== false}
    <Slider thick value={on ? l.level : 0} label="{l.name} level" disabled={dis} onchange={(v, fin) => store.setLight(l.id, v, fin)} />
  {/if}
</div>
<style>
  .lp { display: flex; flex-direction: column; gap: 2px; width: 100%; min-width: 0; padding: 4px var(--s3) var(--s3) var(--s4); border-radius: 16px; background: var(--info-soft); box-shadow: inset 0 0 0 1px var(--glass-edge), 0 2px 8px rgba(0,0,0,.12); text-align: left; }
  .lp:not(:has(:global(.slider))) { padding-bottom: 4px; }
  .top { display: flex; align-items: center; gap: var(--s2); min-width: 0; }
  .nm { flex: 1; min-width: 0; font-size: 15px; font-weight: 500; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .pal { position: relative; flex: none; display: grid; place-items: center; width: 44px; height: 44px; margin: 0 -8px 0 0; padding: 0; border: 0; border-radius: 50%; background: none; color: var(--muted); cursor: pointer; }
  .pal i { position: absolute; right: 6px; bottom: 6px; width: 11px; height: 11px; border-radius: 50%; box-shadow: 0 0 0 1.5px var(--hairline); }
  .pc { flex: none; font-size: 14px; color: var(--muted); font-variant-numeric: tabular-nums; }
  .lp :global(.switch[aria-checked="true"] .track) { background: #e8a855; }
</style>
