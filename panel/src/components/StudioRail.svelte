<script lang="ts">
  import { onDestroy } from 'svelte';
  import Icon from './Icon.svelte';
  import WeatherIcon from './WeatherIcon.svelte';
  import { store } from '../lib/store.svelte';
  import { ui } from '../lib/ui.svelte';
  import { navItems, type NavPage } from '../lib/nav';
  import { securityLevel } from '../lib/security';
  import { alarmNavLabel } from '../lib/model';
  import { createRailHold } from '../lib/rail';
  import { weatherOptions } from '../lib/weatherprefs.svelte';
  import { conditionLabel, fmtWeatherTemp, iconAt, pickWeather } from '../lib/weather';

  const d = $derived(store.data);
  const route = $derived(store.route);
  const active = $derived(route.page === 'room' || route.page === 'floorplan' ? 'home' : route.page);
  const items = $derived(navItems(d));
  const secLevel = $derived(securityLevel(d.alarms));
  const secName = $derived(alarmNavLabel(d.alarms));
  const w = $derived(pickWeather(d.weather, weatherOptions.prefs));
  const weatherIcon = $derived(w ? iconAt(w.condition, null, new Date(store.tick).getHours()) : 'unknown');
  const weatherTemp = $derived(w ? fmtWeatherTemp(w.temperature, w.unit) : '');
  const weatherLabel = $derived(w ? 'Weather: ' + weatherTemp + ', ' + conditionLabel(w.condition) + '. Open forecast' : '');

  let popoutOpen = $state(false);
  const hold = createRailHold({
    onChange: (open) => { popoutOpen = open; },
  });

  onDestroy(() => hold.destroy());

  function onDown(id: string, e: PointerEvent) {
    if (e.pointerType === 'mouse' && e.button !== 0) return;
    hold.down(id, e.clientX, e.clientY, e.pointerId);
  }

  function onMove(e: PointerEvent) {
    hold.move(e.clientX, e.clientY, e.pointerId);
  }

  function onUp(e: PointerEvent) {
    hold.up(e.pointerId);
  }

  function onCancel(e: PointerEvent) {
    hold.cancel(e.pointerId);
  }

  function onClick(page: NavPage) {
    if (!hold.shouldHandleClick()) return;
    ui.close();
    store.go({ page });
  }

  function onFavClick() {
    if (!hold.shouldHandleClick()) return;
    ui.open({ t: 'scenes' });
  }

  function onWeatherClick() {
    if (!hold.shouldHandleClick()) return;
    ui.open({ t: 'weather' });
  }

  function pick(page: NavPage) {
    ui.close();
    store.go({ page });
    hold.close();
  }

  function pickFavourites() {
    ui.open({ t: 'scenes' });
    hold.close();
  }

  function pickWeatherPopup() {
    ui.open({ t: 'weather' });
    hold.close();
  }

  function onKey(e: KeyboardEvent) {
    if (popoutOpen && e.key === 'Escape') {
      e.preventDefault();
      hold.close();
    }
  }
</script>

<svelte:window onkeydown={onKey} onpointerup={onUp} onpointercancel={onCancel} />

<nav class="st-rail" aria-label="Navigation">
  <button
    class="st-rail-btn"
    class:active={ui.popup?.t === 'scenes'}
    data-testid="rail-item-favourites"
    aria-label="Favorites and scenes"
    title="Favorites and scenes (hold for labels)"
    onpointerdown={(e) => onDown('favourites', e)}
    onpointermove={onMove}
    onpointerup={onUp}
    onpointercancel={onCancel}
    oncontextmenu={(e) => e.preventDefault()}
    onclick={onFavClick}
  >
    <Icon name="scene" size="sm" />
  </button>
  <div class="st-rail-sep" aria-hidden="true"></div>
  {#each items as it (it.page)}
    <button
      class="st-rail-btn"
      class:active={active === it.page}
      data-testid="rail-item-{it.page}"
      aria-label={it.page === 'security' ? secName : it.label}
      aria-current={active === it.page ? 'page' : undefined}
      title="{it.label} (hold for labels)"
      onpointerdown={(e) => onDown(it.page, e)}
      onpointermove={onMove}
      onpointerup={onUp}
      onpointercancel={onCancel}
      oncontextmenu={(e) => e.preventDefault()}
      onclick={() => onClick(it.page)}
    >
      <Icon name={it.icon} size="sm" />
      {#if it.page === 'security' && secLevel !== 'none'}
        <i class="secdot {secLevel}" data-testid="security-dot" aria-hidden="true"></i>
      {/if}
    </button>
  {/each}

  {#if w}
    <button
      class="st-rail-btn st-rail-weather"
      class:active={ui.popup?.t === 'weather'}
      data-testid="rail-weather"
      aria-label={weatherLabel}
      title={weatherLabel}
      onpointerdown={(e) => onDown('weather', e)}
      onpointermove={onMove}
      onpointerup={onUp}
      onpointercancel={onCancel}
      oncontextmenu={(e) => e.preventDefault()}
      onclick={onWeatherClick}
    >
      <WeatherIcon name={weatherIcon} size="sm" />
    </button>
  {/if}

  {#if popoutOpen}
    <div
      class="st-popout-backdrop"
      aria-hidden="true"
      onpointerdown={(e) => { e.preventDefault(); hold.close(); }}
      onclick={() => hold.close()}
    ></div>
    <div class="st-popout" role="menu" data-testid="rail-popout" aria-label="Pages">
      <button
        class="st-popout-item"
        role="menuitem"
        class:active={ui.popup?.t === 'scenes'}
        data-testid="rail-popout-favourites"
        onclick={pickFavourites}
      >
        <Icon name="scene" size="sm" />
        <span>Favorites</span>
      </button>
      <div class="st-popout-sep" aria-hidden="true"></div>
      {#each items as it (it.page)}
        <button
          class="st-popout-item"
          role="menuitem"
          class:active={active === it.page}
          data-testid="rail-popout-{it.page}"
          aria-label={it.page === 'security' ? secName : undefined}
          aria-current={active === it.page ? 'page' : undefined}
          onclick={() => pick(it.page)}
        >
          <Icon name={it.icon} size="sm" />
          <span>{it.label}</span>
          {#if it.page === 'security' && secLevel !== 'none'}
            <i class="secdot {secLevel}" data-testid="security-dot" aria-hidden="true"></i>
          {/if}
        </button>
      {/each}
      {#if w}
        <div class="st-popout-sep" aria-hidden="true"></div>
        <button
          class="st-popout-item st-popout-weather"
          role="menuitem"
          class:active={ui.popup?.t === 'weather'}
          data-testid="rail-popout-weather"
          onclick={pickWeatherPopup}
        >
          <WeatherIcon name={weatherIcon} size="sm" />
          <span>Weather</span>
          <span class="st-popout-val">{weatherTemp}</span>
        </button>
      {/if}
    </div>
  {/if}
</nav>
