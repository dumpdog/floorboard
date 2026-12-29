<script lang="ts">
  // Thermostat dial (reference 02): 270 degree ring, big temperature with a small decimal, setpoint handle(s) you can drag, -/+ buttons for exact presses.
  // Heat/cool pair: the band between the two setpoints is lit and both handles move; single setpoint: the ring fills up to the handle.
  import Icon from './Icon.svelte';
  import ModePicker from './ModePicker.svelte';
  import { store } from '../lib/store.svelte';
  import { climateActionLabel, climateActiveKind, climateStatus, fmtHumidity, stepSetpoint } from '../lib/model';
  import { arcPath, dialRange, pointToValue, polar, splitTemp, valueToAngle } from '../lib/dial';
  import type { Thermostat } from '../lib/protocol';

  let { t, compact = false, uniform = false, small = false }: { t: Thermostat; compact?: boolean; uniform?: boolean; small?: boolean } = $props();
  type Which = 'single' | 'heat' | 'cool';
  const off = $derived(!t.online || !store.online);
  const range = $derived(dialRange(t.units, t.minTemp, t.maxTemp));
  const R = 118, C = 150;
  const pair = $derived(t.setpointHeat !== null || t.setpointCool !== null);
  const handles = $derived<{ which: Which; label: string; value: number | null }[]>(
    pair ? [{ which: 'heat', label: 'Heat', value: t.setpointHeat }, { which: 'cool', label: 'Cool', value: t.setpointCool }]
      : t.setpoint !== null ? [{ which: 'single', label: 'Setpoint', value: t.setpoint }] : []);
  const ang = (v: number) => valueToAngle(v, range.min, range.max);
  const temp = $derived(splitTemp(t.currentTemp));
  const tempAng = $derived(t.currentTemp === null ? null : ang(t.currentTemp));
  const lit = $derived.by(() => {
    if (pair && t.setpointHeat !== null && t.setpointCool !== null) return arcPath(C, C, R, ang(t.setpointHeat), ang(t.setpointCool));
    const v = t.setpoint ?? t.setpointHeat ?? t.setpointCool;
    return v === null ? '' : arcPath(C, C, R, 135, Math.max(136, ang(v)));
  });
  const kind = $derived(climateActiveKind(t));
  const humidity = $derived(fmtHumidity(t.humidity));

  let svg: SVGSVGElement;
  let drag: Which | null = null;
  function touchValue(e: PointerEvent): number {
    const m = svg.getScreenCTM()!.inverse();
    const p = new DOMPoint(e.clientX, e.clientY).matrixTransform(m);
    return pointToValue(C, C, p.x, p.y, range.min, range.max, t.step || 1);
  }
  // Only a handle takes a drag: the rest of the ring belongs to the page, so a swipe across a dial scrolls and never changes a setpoint.
  let last = 0;
  function down(e: PointerEvent, which: Which, value: number) {
    if (off) return;
    drag = which; last = value;
    (e.currentTarget as HTMLElement).setPointerCapture(e.pointerId);
  }
  function move(e: PointerEvent) { if (drag) { last = touchValue(e); apply(last, false); } }
  function up() { if (!drag) return; apply(last, true); drag = null; }
  function apply(v: number, final: boolean) {
    if (!drag) return;
    let x = v;
    if (drag === 'heat' && t.setpointCool !== null) x = Math.min(x, t.setpointCool);   // keep the pair ordered; the driver still enforces its own deadband
    if (drag === 'cool' && t.setpointHeat !== null) x = Math.max(x, t.setpointHeat);
    store.setThermostatSetpoint(t.id, drag, x, final);
  }
  const press = (which: Which, value: number | null, dir: 1 | -1) => store.setThermostatSetpoint(t.id, which, stepSetpoint(value, dir, t.step, t.units, t.minTemp, t.maxTemp));
  /** The small ring has room for the action only; its setpoint is right beside it. */
  const status = $derived(small && t.online ? climateActionLabel(t) || 'Off' : climateStatus(t));
</script>

<div class="dial {kind}" class:compact class:uni={uniform} class:small>
  <div class="ring">
    <svg bind:this={svg} viewBox="0 18 300 244" role="group" aria-label="{t.name} dial">
      <path d={arcPath(C, C, R, 135, 405)} class="track" />
      {#if lit}<path d={lit} class="lit" />{/if}
      {#if tempAng !== null}{@const p = polar(C, C, R - 20, tempAng)}<circle class="cur" cx={p.x} cy={p.y} r="5" />{/if}
      {#each handles as h (h.which)}
        {#if h.value !== null}{@const p = polar(C, C, R, ang(h.value))}<circle class="handle" cx={p.x} cy={p.y} r="12" style="fill: {h.which === 'cool' ? '#4fc3f7' : h.which === 'heat' ? '#ffab40' : '#fff'}" />{/if}
      {/each}
    </svg>
    {#each handles as h (h.which)}
      {#if h.value !== null}{@const p = polar(C, C, R, ang(h.value))}
        <div class="grab" aria-hidden="true" data-testid="dial-handle" style="left: {p.x / 3}%; top: {(p.y - 18) / 2.44}%" onpointerdown={(e) => down(e, h.which, h.value!)} onpointermove={move} onpointerup={up} onpointercancel={up}></div>{/if}
    {/each}
    <div class="center">
      <div class="mode">{status}</div>
      <div class="big"><span class="w">{temp.whole}</span>{#if temp.whole !== '--'}<sup><span class="u">°{t.units}</span>{#if temp.frac}<span class="f">.{temp.frac}</span>{/if}</sup>{/if}</div>
      {#if humidity}<div class="hum" aria-label="Humidity {humidity}"><Icon name="drop" size="sm" />{humidity}</div>{/if}
      <div class="name" title={t.name}>{t.name}</div>
    </div>
  </div>
  <div class="sps">
    {#each handles as h (h.which)}
      <div class="sp">
        <button class="btn icon-only" aria-label="{t.name} {h.label} lower" disabled={off || h.value === null} onclick={() => press(h.which, h.value, -1)}><Icon name="minus" /></button>
        <div class="v"><span class="l">{h.label}</span><span class="n" aria-label="{t.name} {h.label} setpoint">{h.value === null ? '--' : (Math.round(h.value * 10) / 10) + '°'}</span></div>
        <button class="btn icon-only" aria-label="{t.name} {h.label} raise" disabled={off || h.value === null} onclick={() => press(h.which, h.value, 1)}><Icon name="plus" /></button>
      </div>
    {/each}
  </div>
  {#if t.availableModes.length > 0}
    <ModePicker {t} />
  {/if}
</div>

<style>
  .dial { display: flex; flex-direction: column; align-items: center; gap: var(--s3); }
  /* The ring is sized by --dial-w (default 300px; Climate sets it from the card width with a container query unit); the type scales with it. */
  .dial { --w: var(--dial-w, 300px); }
  .dial { --tone: var(--muted); }
  .heating { --tone: #ffab40; }
  .cooling { --tone: #4fc3f7; }
  .compact { --w: 230px; }
  .ring { position: relative; width: var(--w); height: calc(var(--w) * .8133); }
  .uni { height: 100%; }
  .uni .sps { min-height: 56px; align-items: center; flex-wrap: nowrap; gap: var(--s2); }
  .uni .sp { gap: 4px; }
  .uni .v { min-width: 40px; }
  .uni .sp :global(.btn.icon-only) { width: 44px; min-width: 44px; height: 44px; min-height: 44px; padding: 0; }
  .uni :global(.modes) { margin-top: auto; min-height: 44px; }
  svg { width: 100%; height: 100%; }
  .grab { position: absolute; z-index: 1; width: 48px; height: 48px; margin: -24px 0 0 -24px; border-radius: 50%; touch-action: none; cursor: grab; }
  .track { fill: none; stroke: var(--border); stroke-width: 14; stroke-linecap: round; }
  .lit { fill: none; stroke: var(--tone); stroke-width: 14; stroke-linecap: round; opacity: .9; }
  .cur { fill: var(--ink); opacity: .85; }
  .handle { stroke: rgba(0,0,0,.35); stroke-width: 3; }
  .center { position: absolute; inset: 14px 0 0 0; display: flex; flex-direction: column; align-items: center; justify-content: center; pointer-events: none; gap: 2px; }
  .mode { font-size: calc(var(--w) * .05); font-weight: 500; white-space: nowrap; }
  .heating .mode::before, .cooling .mode::before { content: ''; display: inline-block; width: .5em; height: .5em; margin-right: .4em; border-radius: 50%; background: var(--tone); vertical-align: .1em; }
  .idle .mode, .off .mode { color: var(--muted); }
  .big { font-size: calc(var(--w) * .2133); font-weight: 300; line-height: 1; display: flex; align-items: flex-start; font-variant-numeric: tabular-nums; }
  sup { font-size: calc(var(--w) * .0733); font-weight: 400; display: flex; flex-direction: column; line-height: 1.1; padding-top: calc(var(--w) * .02); margin-left: 2px; vertical-align: top; }
  .f { color: var(--ink); }
  .u { color: var(--muted); }
  .hum { display: flex; align-items: center; gap: 3px; font-size: 13px; color: var(--muted); font-variant-numeric: tabular-nums; }
  .hum :global(.icon) { width: 13px; height: 13px; }
  .name { font-size: 13px; color: var(--muted); max-width: calc(var(--w) * .5); text-align: center; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .sps { display: flex; gap: var(--s4); justify-content: center; flex-wrap: wrap; }
  .sp { display: flex; align-items: center; gap: var(--s2); }
  .v { display: flex; flex-direction: column; align-items: center; min-width: 64px; }
  .v .l { font-size: 12px; color: var(--muted); }
  .v .n { font-size: 22px; font-variant-numeric: tabular-nums; }
  /* Climate on phones and in the app: a small ring with the buttons beside it, so several thermostats fit on the screen */
  .small { --w: 138px; display: grid; grid-template-columns: var(--w) minmax(0, 1fr); gap: 10px var(--s4); align-items: center; justify-items: center; }
  .small .name { display: none; }
  .small .mode { font-size: 12px; }
  .small .big { font-size: 36px; } .small sup { font-size: 13px; }
  .small .sps { flex-direction: column; gap: 6px; }
  .small .sp :global(.btn.icon-only) { width: 44px; min-width: 44px; height: 44px; min-height: 44px; padding: 0; }
  .small .v { min-width: 52px; }
  .small :global(.modes) { grid-column: 2; gap: 6px; flex-wrap: nowrap; }
  .small :global(.modes .chip) { padding: 0 13px; }
  .small .ring { grid-row: 1 / span 2; }
  .small .sps:empty { display: none; }
  .small:not(:has(.sp)) :global(.modes) { grid-row: 1 / span 2; }
</style>
