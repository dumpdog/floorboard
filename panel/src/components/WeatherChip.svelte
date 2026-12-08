<script lang="ts">
  // Compact weather button for the sidebar: icon, temperature and condition. Opens the forecast popup.
  import WeatherIcon from './WeatherIcon.svelte';
  import { store } from '../lib/store.svelte';
  import { ui } from '../lib/ui.svelte';
  import { weatherOptions } from '../lib/weatherprefs.svelte';
  import { conditionLabel, fmtWeatherTemp, iconAt, pickWeather } from '../lib/weather';
  const w = $derived(pickWeather(store.data.weather, weatherOptions.prefs));
</script>
{#if w}
  <button class="wchip" data-testid="weather-chip" aria-label="Weather: {fmtWeatherTemp(w.temperature, w.unit)}, {conditionLabel(w.condition)}. Open forecast" onclick={() => ui.open({ t: 'weather' })}>
    <WeatherIcon name={iconAt(w.condition, null, new Date(store.tick).getHours())} />
    <span class="wt">{fmtWeatherTemp(w.temperature, w.unit)}</span>
    <span class="wc">{conditionLabel(w.condition)}</span>
  </button>
{/if}
<style>
  .wchip { display: flex; align-items: center; gap: 10px; min-height: 48px; padding: 0 14px; border: 0; border-radius: 24px; color: var(--ink); cursor: pointer; text-align: left; background: var(--glass-sheen), var(--glass-1); box-shadow: inset 0 1px 0 var(--glass-hi), inset 0 0 0 1px var(--glass-edge); transition: transform .22s var(--spring); }
  .wchip:active { transform: scale(.97); }
  .wt { font-size: 22px; font-weight: 300; font-variant-numeric: tabular-nums; }
  .wc { flex: 1; min-width: 0; font-size: 13px; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; text-align: right; }
</style>
