<script lang="ts">
  // Weather card: current conditions, optional hourly strip and daily forecast, and a small settings panel (per device: which entity, what to show).
  import Icon from './Icon.svelte';
  import WeatherIcon from './WeatherIcon.svelte';
  import { store } from '../lib/store.svelte';
  import { weatherOptions } from '../lib/weatherprefs.svelte';
  import { conditionLabel, dayLabel, fmtDeg, fmtValue, fmtWeatherTemp, hourLabel, iconAt, pickWeather, popText, upcomingHours, type WeatherShow } from '../lib/weather';

  let { popup = false }: { popup?: boolean } = $props();
  const list = $derived(store.data.weather);
  const prefs = $derived(weatherOptions.prefs);
  const w = $derived(pickWeather(list, prefs));
  const now = $derived(new Date(store.tick));
  const hours = $derived(w ? upcomingHours(w.hourly, now, 24) : []);
  const days = $derived(w ? w.daily.slice(0, 7) : []);
  const showHourly = $derived((prefs.show === 'both' || prefs.show === 'hourly') && hours.length > 0);
  const showDaily = $derived((prefs.show === 'both' || prefs.show === 'daily') && days.length > 0);
  let settings = $state(false);
  const SHOW: [WeatherShow, string][] = [['both', 'Hourly and daily'], ['hourly', 'Hourly'], ['daily', 'Daily'], ['current', 'Current only']];
</script>

{#if w}
  <section class="wx card" class:popup data-testid="weather-card" aria-label="Weather">
    <div class="top">
      <WeatherIcon name={iconAt(w.condition, null, now.getHours())} size="xl" />
      <div class="now">
        <div class="temp" data-testid="weather-temp">{fmtWeatherTemp(w.temperature, w.unit, 1)}</div>
        <div class="cond">{conditionLabel(w.condition)}</div>
      </div>
      <button class="gear round" class:on={settings} aria-label="Weather options" aria-expanded={settings} onclick={() => (settings = !settings)}><Icon name="sliders" size="sm" /></button>
    </div>
    <div class="facts hint small">
      <span class="place">{w.name}</span>
      {#if w.humidity !== null}<span>Humidity {Math.round(w.humidity)}%</span>{/if}
      {#if w.windSpeed !== null}<span>Wind {fmtValue(w.windSpeed, w.windUnit)}</span>{/if}
      {#if w.pressure !== null}<span>{fmtValue(w.pressure, w.pressureUnit)}</span>{/if}
    </div>

    {#if settings}
      <div class="opts" role="group" aria-label="Weather options" data-testid="weather-options">
        {#if list.length > 1}
          <div class="oh">Weather source</div>
          <div class="seg">{#each list as x (x.id)}<button class="chip" class:active={x.id === w.id} aria-pressed={x.id === w.id} onclick={() => weatherOptions.setEntity(x.name)}>{x.name}</button>{/each}</div>
        {/if}
        <div class="oh">Show</div>
        <div class="seg">{#each SHOW as [v, label] (v)}<button class="chip" class:active={prefs.show === v} aria-pressed={prefs.show === v} onclick={() => weatherOptions.setShow(v)}>{label}</button>{/each}</div>
      </div>
    {/if}

    <div class="fc">
    {#if showHourly}
      <div class="hourly" role="list" aria-label="Hourly forecast" data-testid="weather-hourly">
        {#each hours as h, i (h.time + i)}
          <div class="hr" role="listitem">
            <span class="hl">{i === 0 ? 'Now' : hourLabel(h.time)}</span>
            <WeatherIcon name={iconAt(h.condition, h.time, 12)} size="sm" />
            <span class="ht">{fmtDeg(h.temperature)}</span>
            <span class="hp">{popText(h.precipitationProbability) || ' '}</span>
          </div>
        {/each}
      </div>
    {/if}
    {#if showDaily}
      <div class={popup ? 'daily' : 'dstrip'} role="list" aria-label="Daily forecast" data-testid="weather-daily">
        {#each days as dd, i (dd.time + i)}
          {#if popup}
            <div class="day" role="listitem">
              <span class="dl">{dayLabel(dd.time, now)}</span>
              <WeatherIcon name={iconAt(dd.condition, null, 12)} size="sm" />
              <span class="dp">{popText(dd.precipitationProbability)}</span>
              <span class="dlow">{fmtDeg(dd.low)}</span><span class="dhigh">{fmtDeg(dd.high)}</span>
            </div>
          {:else}
            <div class="dt" role="listitem">
              <span class="hl">{dayLabel(dd.time, now)}</span>
              <WeatherIcon name={iconAt(dd.condition, null, 12)} size="sm" />
              <span class="ht">{fmtDeg(dd.high)}</span>
              <span class="hp lo">{fmtDeg(dd.low)}</span>
            </div>
          {/if}
        {/each}
      </div>
    {/if}
    </div>
  </section>
{/if}

<style>
  .wx { gap: var(--s3); position: relative; }
  .fc { display: flex; flex-direction: column; gap: var(--s3); min-width: 0; }
  /* wide cards (landscape phones, foldables): current conditions on the left, strips on the right */
  @media (min-width: 700px) {
    .wx:not(.popup) { display: grid; grid-template-columns: 250px minmax(0, 1fr); grid-template-areas: "top fc" "facts fc" "opts fc"; align-content: start; column-gap: var(--s6); }
    .wx:not(.popup) .top { grid-area: top; } .wx:not(.popup) .facts { grid-area: facts; } .wx:not(.popup) .opts { grid-area: opts; } .wx:not(.popup) .fc { grid-area: fc; }
    .wx:not(.popup) .hourly, .wx:not(.popup) .dstrip { margin: 0; padding: 0 0 4px; }
  }
  .wx.popup { background: none; box-shadow: none; padding: 0; border-radius: 0; }
  .top { display: flex; align-items: center; gap: var(--s4); }
  .top :global(.icon.xl) { width: 56px; height: 56px; stroke-width: 1.4; }
  .now { flex: 1; min-width: 0; }
  .temp { font-size: 44px; font-weight: 200; line-height: 1; font-variant-numeric: tabular-nums; }
  .cond { font-size: 17px; color: var(--muted); margin-top: 2px; }
  .gear { flex: none; align-self: flex-start; }
  .facts { display: flex; flex-wrap: wrap; gap: 2px 14px; }
  .place { color: var(--ink); }
  .opts { display: flex; flex-direction: column; gap: var(--s2); padding: var(--s3); border-radius: 18px; background: var(--sunken); }
  .oh { font-size: 13px; font-weight: 600; color: var(--muted); }
  .hourly, .dstrip { display: flex; gap: 2px; overflow-x: auto; margin: 0 calc(var(--s4) * -1); padding: 4px var(--s4) 6px; scrollbar-width: none; overscroll-behavior-x: contain; }
  .hourly::-webkit-scrollbar, .dstrip::-webkit-scrollbar { display: none; }
  .popup .hourly { margin: 0; padding: 4px 0 6px; }
  .hr, .dt { flex: none; width: 56px; display: flex; flex-direction: column; align-items: center; gap: 4px; padding: 8px 0; border-radius: 16px; background: var(--glass-1); }
  .hl { font-size: 12px; color: var(--muted); }
  .ht { font-size: 16px; font-variant-numeric: tabular-nums; }
  .hp { font-size: 11px; color: var(--glow); min-height: 14px; }
  .hp.lo { color: var(--muted); font-size: 13px; }
  .dt { width: 68px; }
  .daily { display: grid; grid-template-columns: repeat(auto-fit, minmax(260px, 1fr)); gap: 0 var(--s6); }
  .day { display: grid; grid-template-columns: minmax(0, 1fr) 28px 40px 36px 36px; align-items: center; gap: 8px; min-height: 44px; border-top: 1px solid var(--hairline); }
  .dl { font-size: 16px; }
  .dp { font-size: 12px; color: var(--glow); text-align: right; }
  .dlow { color: var(--muted); text-align: right; font-variant-numeric: tabular-nums; }
  .dhigh { text-align: right; font-variant-numeric: tabular-nums; font-weight: 500; }
</style>
