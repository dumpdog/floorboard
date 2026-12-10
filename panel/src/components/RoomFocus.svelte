<script lang="ts">
  // The room last controlled, on Home: its lights as sliders, a single setpoint and the scenes. The header opens the whole room.
  import Icon from './Icon.svelte';
  import Slider from './Slider.svelte';
  import { store } from '../lib/store.svelte';
  import { fmtTemp, roomLights, roomScenes, roomThermostats, stepSetpoint } from '../lib/model';
  let { roomId, last, onopen }: { roomId: number; last: boolean; onopen: () => void } = $props();
  const MAX = 5;
  const d = $derived(store.data);
  const room = $derived(d.rooms.find((r) => r.id === roomId));
  const lights = $derived(roomLights(d, roomId));
  const scenes = $derived(roomScenes(d, roomId).slice(0, 4));
  const thermo = $derived(roomThermostats(d, roomId).find((t) => t.currentTemp !== null));
</script>
{#if room}
  <section class="rf card" data-testid="room-focus" aria-label="{room.name}, {last ? 'last used room' : 'room'}">
    <button class="head" aria-label="Open {room.name}" onclick={onopen}>
      <span class="nm">{room.name}</span>
      {#if thermo}<span class="tp">{fmtTemp(thermo.currentTemp, thermo.units)}</span>{/if}
      <Icon name="chevron" size="sm" />
    </button>
    {#each lights.slice(0, MAX) as l (l.id)}
      {@const dis = !l.online || !store.online}
      <div class="lr">
        <button class="round" class:on={l.on} aria-pressed={l.on} aria-label="{l.name} on" disabled={dis} onclick={() => store.toggleLight(l.id)}><Icon name="bulb" size="sm" /></button>
        <div class="lc">
          <div class="lt"><span>{l.name}</span><span class="pc">{!l.online ? 'Offline' : l.on ? Math.round(l.level * 100) + '%' : 'Off'}</span></div>
          <Slider value={l.on ? l.level : 0} label="{l.name} level" disabled={dis} onchange={(v, fin) => store.setLight(l.id, v, fin)} />
        </div>
      </div>
    {/each}
    {#if lights.length > MAX}<button class="more" onclick={onopen}>{lights.length - MAX} more lights</button>{/if}
    {#if thermo && thermo.setpoint !== null}
      {@const off = !thermo.online || !store.online}
      <div class="sp"><span class="sl">Set to</span>
        <button class="round" aria-label="{thermo.name} lower" disabled={off} onclick={() => store.setThermostatSetpoint(thermo.id, 'single', stepSetpoint(thermo.setpoint, -1, thermo.step, thermo.units))}><Icon name="minus" size="sm" /></button>
        <span class="sv">{fmtTemp(thermo.setpoint, thermo.units)}</span>
        <button class="round" aria-label="{thermo.name} raise" disabled={off} onclick={() => store.setThermostatSetpoint(thermo.id, 'single', stepSetpoint(thermo.setpoint, 1, thermo.step, thermo.units))}><Icon name="plus" size="sm" /></button>
      </div>
    {/if}
    {#if scenes.length > 0}<div class="seg">{#each scenes as s (s.id)}<button class="chip" class:active={s.active} disabled={!store.online} onclick={() => store.recallScene(s.id)}>{s.name}</button>{/each}</div>{/if}
  </section>
{/if}
<style>
  .rf { flex: none; gap: 6px; padding: 8px 14px 14px; }
  .head { display: flex; align-items: center; gap: 10px; min-height: 44px; padding: 0 2px; border: 0; background: none; color: var(--ink); font: inherit; text-align: left; cursor: pointer; }
  .nm { flex: 1; min-width: 0; font-size: 18px; font-weight: 500; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .tp { color: var(--muted); font-size: 15px; }
  .lr { display: flex; align-items: center; gap: 12px; }
  .round { flex: none; width: 44px; height: 44px; -webkit-backdrop-filter: none; backdrop-filter: none; box-shadow: inset 0 0 0 1px var(--glass-edge); }
  .round:disabled { opacity: .45; }
  .lc { flex: 1; min-width: 0; padding-top: 4px; }
  .lt { display: flex; justify-content: space-between; gap: 10px; font-size: 14px; line-height: 1.2; margin-bottom: -8px; }
  .lt span:first-child { min-width: 0; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .pc { color: var(--muted); font-variant-numeric: tabular-nums; }
  .lc :global(.slider) { margin: 0 14px 0 10px; height: 44px; }
  .more { min-height: 44px; border: 0; background: none; color: var(--accent); font: inherit; font-size: 15px; cursor: pointer; }
  .sp { display: flex; align-items: center; gap: 10px; }
  .sl { flex: 1; color: var(--muted); font-size: 15px; }
  .sv { min-width: 56px; text-align: center; font-size: 18px; font-variant-numeric: tabular-nums; }
</style>
