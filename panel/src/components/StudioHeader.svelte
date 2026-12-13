<script lang="ts">
  import Icon from './Icon.svelte';
  import WeatherIcon from './WeatherIcon.svelte';
  import { store } from '../lib/store.svelte';
  import { ui } from '../lib/ui.svelte';
  import { floorplan } from '../lib/floorplan/floorplan.svelte';
  import { weatherOptions } from '../lib/weatherprefs.svelte';
  import { conditionLabel, fmtWeatherTemp, iconAt, pickWeather } from '../lib/weather';

  let { isPlan }: { isPlan: boolean } = $props();

  const TITLES: Record<string, string> = {
    home: 'Home',
    room: 'Home',
    floorplan: 'Home',
    devices: 'Devices',
    media: 'Media',
    climate: 'Climate',
    security: 'Security',
    status: 'Status',
  };

  const title = $derived(TITLES[store.route.page] ?? 'Home');
  const time = $derived(new Date(store.tick).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit', hour12: false }));
  const w = $derived(pickWeather(store.data.weather, weatherOptions.prefs));
  const weatherLabel = $derived(w ? 'Weather: ' + fmtWeatherTemp(w.temperature, w.unit) + ', ' + conditionLabel(w.condition) : '');
  const status = $derived(store.route.page === 'status');

  function toggleEdit() {
    floorplan.editing = !floorplan.editing;
    ui.close();
  }
</script>

<header class="st-head" data-testid="studio-header">
  <div class="st-brand" aria-hidden="true">
    <svg viewBox="0 0 28 28" fill="none" stroke="currentColor" stroke-width="2.1" stroke-linecap="round" stroke-linejoin="round">
      <path d="M14 3.5L23 8.7v10.6L14 24.5 5 19.3V8.7L14 3.5z" />
      <path d="M5 8.7l9 5.3 9-5.3M14 14v10.5" />
      <path d="M9.5 11.35v6.1M18.5 16.55l-4.5 2.6" />
    </svg>
  </div>
  <h1 class="st-title">{title}</h1>
  <div class="st-clock" aria-label="Time">{time}</div>
  <div class="st-actions" role="toolbar" aria-label="Quick actions">
    {#if w}
      <button class="st-icon-btn" data-testid="studio-weather" aria-label={weatherLabel} title={weatherLabel} onclick={() => ui.open({ t: 'weather' })}>
        <WeatherIcon name={iconAt(w.condition, null, new Date(store.tick).getHours())} size="sm" />
      </button>
    {/if}
    <button class="st-icon-btn" data-testid="studio-favourites" aria-label="Favorites and scenes" title="Favorites and scenes" onclick={() => ui.open({ t: 'scenes' })}>
      <Icon name="scene" size="sm" />
    </button>
    {#if isPlan}
      <button class="st-icon-btn" class:on={floorplan.editing} data-testid="studio-edit" aria-pressed={floorplan.editing} aria-label={floorplan.editing ? 'Done editing' : 'Edit floor plan'} title={floorplan.editing ? 'Done editing' : 'Edit floor plan'} onclick={toggleEdit}>
        <Icon name="edit" size="sm" />
      </button>
    {/if}
    <button class="st-icon-btn" class:on={status} data-testid="studio-settings" aria-current={status ? 'page' : undefined} aria-label="Settings and status" title="Settings and status" onclick={() => store.go(status ? { page: 'home' } : { page: 'status' })}>
      <Icon name="settings" size="sm" />{#if !store.online}<span class="badge">!</span>{/if}
    </button>
  </div>
</header>
