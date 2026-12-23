<script lang="ts">
  // A fan and, when it has one, its light: two separate sets of controls in one popup.
  import FanControl from '../components/FanControl.svelte';
  import Icon from '../components/Icon.svelte';
  import Slider from '../components/Slider.svelte';
  import { store } from '../lib/store.svelte';
  import { fanLight } from '../lib/model';
  let { id, lightId = null }: { id: number; lightId?: number | null } = $props();
  const fan = $derived(store.data.fans.find((x) => x.id === id));
  const light = $derived(fan ? fanLight(store.data, { roomId: fan.roomId, lightId: lightId ?? fan.lightId }) : undefined);
  const dis = $derived(!light?.online || !store.online);
  const lightName = $derived(!light || light.name === fan?.name ? 'Light' : light.name);
</script>
{#if fan}
  <div class="fp">
    <FanControl {fan} title="Fan" full />
    {#if light}
      <div class="ls" role="group" aria-label="{light.name} light">
        <div class="hd">
          <Icon name="bulb" />
          <span class="tx"><span class="nm" title={light.name}>{lightName}</span><span class="st">{!light.online ? 'Offline' : !light.on ? 'Off' : light.dimmable === false ? 'On' : Math.round(light.level * 100) + '%'}</span></span>
          <button class="round" class:on={light.on} aria-pressed={light.on} aria-label="{light.name} light power" disabled={dis} onclick={() => store.toggleLight(light.id)}><Icon name="power" /></button>
        </div>
        {#if light.dimmable !== false}
          <div class="sl"><Slider value={light.on ? light.level : 0} label="{light.name} brightness" disabled={dis} onchange={(v, fin) => store.setLight(light.id, v, fin)} /></div>
        {/if}
      </div>
    {/if}
  </div>
{:else}<div class="empty">This fan is gone.</div>{/if}
<style>
  .fp { display: flex; flex-direction: column; gap: var(--s4); width: min(380px, 100%); min-width: min(300px, 80vw); margin: 0 auto; }
  .ls { display: flex; flex-direction: column; gap: var(--s2); padding-top: var(--s4); border-top: 1px solid var(--hairline); }
  .hd { display: flex; align-items: center; gap: var(--s3); min-height: 48px; }
  .tx { flex: 1; min-width: 0; display: flex; flex-direction: column; line-height: 1.2; }
  .nm { font-size: 15px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .st { font-size: 13px; color: var(--muted); font-variant-numeric: tabular-nums; }
  .round { flex: none; width: 48px; height: 48px; }
  .round:disabled { opacity: .45; }
  .sl { display: flex; }
</style>
