<script lang="ts">
  // One light as a horizontal card: name, state and switch; a dimmable light has a full width brightness slider under them.
  import Slider from '../components/Slider.svelte';
  import Switch from '../components/Switch.svelte';
  import { store } from '../lib/store.svelte';
  import type { Light } from '../lib/protocol';
  let { l, name = l.name }: { l: Light; name?: string } = $props();
  const dis = $derived(!l.online || !store.online);
  const on = $derived(l.on && l.online);
</script>
<div class="lp" class:off={!l.online} data-testid="light-card">
  <div class="top">
    <span class="nm" title={l.name}>{name}</span>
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
  .pc { flex: none; font-size: 14px; color: var(--muted); font-variant-numeric: tabular-nums; }
  .lp :global(.switch[aria-checked="true"] .track) { background: #e8a855; }
</style>
