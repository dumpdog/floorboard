<script lang="ts">
  // The room last controlled, on Home: its lights and fans as compact toggle pills (tap = toggle, hold = dimmer or speed popup), a single setpoint and the scenes. The header opens the whole room.
  import Icon from './Icon.svelte';
  import { longpress } from '../lib/longpress';
  import { ui } from '../lib/ui.svelte';
  import { store } from '../lib/store.svelte';
  import { fanStateText, fmtTemp, roomFans, roomLights, roomScenes, roomThermostats, stepSetpoint } from '../lib/model';
  let { roomId, last, onopen }: { roomId: number; last: boolean; onopen: () => void } = $props();
  const MAX = 6;
  const dim = (id: number) => ui.open({ t: 'light', id });
  const d = $derived(store.data);
  const room = $derived(d.rooms.find((r) => r.id === roomId));
  const lights = $derived(roomLights(d, roomId));
  const fans = $derived(roomFans(d, roomId));
  const speeds = (id: number) => ui.open({ t: 'fan', id });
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
    {#if lights.length > 0}
      <div class="lg" role="group" aria-label="{room.name} lights">
        {#each lights.slice(0, MAX) as l (l.id)}
          {@const dis = !l.online || !store.online}
          <button class="lp" class:on={l.on} aria-pressed={l.on} aria-label="{l.name}, {!l.online ? 'offline' : l.on ? 'on' : 'off'}, hold to dim" disabled={dis}
            use:longpress={() => dim(l.id)} oncontextmenu={(e) => { e.preventDefault(); dim(l.id); }} onclick={() => store.toggleLight(l.id)}>
            <Icon name="bulb" size="sm" />
            <span class="ln"><span class="n">{l.name}</span><span class="st">{!l.online ? 'Offline' : l.on ? 'On' : 'Off'}</span></span>
          </button>
        {/each}
      </div>
    {/if}
    {#if fans.length > 0}
      <div class="lg" role="group" aria-label="{room.name} fans">
        {#each fans as f (f.id)}
          {@const dis = !f.online || !store.online}
          <button class="lp" class:on={f.online && f.on} aria-pressed={f.on} aria-label="{f.name}, fan {fanStateText(f).toLowerCase()}, hold for speeds" disabled={dis}
            use:longpress={() => speeds(f.id)} oncontextmenu={(e) => { e.preventDefault(); speeds(f.id); }} onclick={() => store.toggleFan(f.id)}>
            <Icon name="fan" size="sm" />
            <span class="ln"><span class="n">{f.name}</span><span class="st">{fanStateText(f)}</span></span>
          </button>
        {/each}
      </div>
    {/if}
    {#if lights.length > MAX}<button class="more" onclick={onopen}>{lights.length - MAX} more lights</button>{/if}
    {#if thermo && thermo.setpoint !== null}
      {@const off = !thermo.online || !store.online}
      <div class="sp"><span class="sl">Set to</span>
        <button class="round" aria-label="{thermo.name} lower" disabled={off} onclick={() => store.setThermostatSetpoint(thermo.id, 'single', stepSetpoint(thermo.setpoint, -1, thermo.step, thermo.units, thermo.minTemp, thermo.maxTemp))}><Icon name="minus" size="sm" /></button>
        <span class="sv">{fmtTemp(thermo.setpoint, thermo.units)}</span>
        <button class="round" aria-label="{thermo.name} raise" disabled={off} onclick={() => store.setThermostatSetpoint(thermo.id, 'single', stepSetpoint(thermo.setpoint, 1, thermo.step, thermo.units, thermo.minTemp, thermo.maxTemp))}><Icon name="plus" size="sm" /></button>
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
  .lg { display: grid; grid-template-columns: repeat(auto-fill, minmax(140px, 1fr)); gap: 8px; }
  .lp { display: flex; align-items: center; gap: 8px; min-height: 44px; min-width: 0; padding: 0 12px; border: 0; border-radius: 22px; color: var(--ink); font: inherit; text-align: left; cursor: pointer; touch-action: manipulation; -webkit-user-select: none; user-select: none; -webkit-touch-callout: none; background: var(--glass-sheen), var(--glass-2); box-shadow: inset 0 1px 0 var(--glass-hi), inset 0 0 0 1px var(--glass-edge); transition: transform .2s var(--spring), background-color .15s; }
  .lp:active { background: var(--btn-press); transform: scale(.97); }
  .lp.on { background: var(--accent-soft); box-shadow: inset 0 1px 0 var(--glass-hi), inset 0 0 0 1.5px var(--warm, var(--accent)); }
  .lp:disabled { opacity: .45; }
  .ln { display: flex; flex-direction: column; min-width: 0; line-height: 1.15; }
  .n { font-size: 14px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .st { font-size: 12px; color: var(--muted); }
  .round { flex: none; width: 44px; height: 44px; -webkit-backdrop-filter: none; backdrop-filter: none; box-shadow: inset 0 0 0 1px var(--glass-edge); }
  .round:disabled { opacity: .45; }
  .more { min-height: 44px; border: 0; background: none; color: var(--accent); font: inherit; font-size: 15px; cursor: pointer; }
  .sp { display: flex; align-items: center; gap: 10px; }
  .sl { flex: 1; color: var(--muted); font-size: 15px; }
  .sv { min-width: 56px; text-align: center; font-size: 18px; font-variant-numeric: tabular-nums; }
</style>
