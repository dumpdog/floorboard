<script lang="ts">
  import Icon from '../components/Icon.svelte';
  import { store } from '../lib/store.svelte';
  import { ui } from '../lib/ui.svelte';
  import { native, foldBox } from '../lib/native.svelte';
  import SettingsPinGate from '../components/SettingsPinGate.svelte';
  import Switch from '../components/Switch.svelte';
  import Slider from '../components/Slider.svelte';
  import { wall } from '../lib/wall.svelte';
  import { DIM_MAX, DIM_MIN, IDLE_CHOICES, parseHHMM } from '../lib/wall-display';
  import FavouritesEditor from '../components/FavouritesEditor.svelte';
  import { favourites } from '../lib/favourites.svelte';
  import { floorplan } from '../lib/floorplan/floorplan.svelte';
  import type { FloorplanTempMode } from '../lib/ui.svelte';
  const TEMPS: [FloorplanTempMode, string][] = [['off', 'Off'], ['room', 'In room name'], ['icons', 'Icons']];
  function editPlan() {
    floorplan.editing = true;
    if (ui.homeView === 'rooms') ui.setHomeView('plan');
    ui.close();
    store.go({ page: 'home' });
  }
  import type { SidePanelMode, TabletLayout } from '../lib/layout';
  import type { ColorTheme, StyleTheme } from '../lib/style';
  const LAYOUTS: [TabletLayout, string][] = [['sidebar', 'Sidebar'], ['top', 'Top bar'], ['bottom', 'Bottom bar']];
  const PANELS: [SidePanelMode, string][] = [['auto', 'Auto'], ['weather', 'Weather'], ['media', 'Media'], ['both', 'Both'], ['none', 'Nothing']];

  const styleLabel = (s: StyleTheme) => s === 'studio' ? 'Studio' : 'Glass';
  const themeLabel = (t: ColorTheme) => t === 'light' ? 'Light' : 'Dark';
  const hasServerDefaults = $derived(ui.serverStyle !== null || store.serverTheme !== null);
  const hasLocalOverride = $derived(ui.hasStyleOverride || store.hasThemeOverride);
  const serverDefaultLabel = $derived([
    ui.serverStyle ? styleLabel(ui.serverStyle) : null,
    store.serverTheme ? themeLabel(store.serverTheme) : null,
  ].filter(Boolean).join(' · '));

  function useServerDefault() {
    ui.clearStyleOverride();
    store.clearThemeOverride();
  }

  // The Android and iOS apps define FloorboardApp: "Change server" goes back to the app's setup screen.
  const app = typeof window === 'undefined' ? undefined : (window as unknown as { FloorboardApp?: { openSetup?: () => void; version?: () => string; isDebug?: () => boolean } }).FloorboardApp;
  const appInfo = (() => { try { return [app?.version?.(), app?.isDebug?.() ? 'debug' : ''].filter(Boolean).join(' ') } catch { return ''; } })();

  const hasPin = $derived(store.hostState?.hasActionPin === true);
  function setDimTime(e: Event, key: 'dimStart' | 'dimEnd'): void {
    const el = e.currentTarget as HTMLInputElement;
    if (parseHHMM(el.value) === null) el.value = wall.prefs[key]; else wall.set({ [key]: el.value });
  }

  const d = $derived(store.data);
  const ago = $derived(store.lastMessageAt ? Math.max(0, Math.round((store.tick - store.lastMessageAt) / 1000)) + ' s ago' : 'never');
</script>

<div class="page-head"><h1>Status</h1></div>
<!-- with a fold: connection, look and layout on the first page, the rest on the second; the PIN pad sits on the second page, like popups -->
<div class="fold2" use:foldBox={{ fold: native.fold }}>
{#if wall.locked}
<div class="fpane"></div>
<div class="fpane"><SettingsPinGate /></div>
{:else}
<div class="fpane">
{#if wall.prefs.lockSettings && hasPin}
<div class="seg"><button class="btn" data-testid="lock-settings-now" onclick={() => (store.settingsUnlocked = false)}><Icon name="lock" />Lock settings now</button></div>
{/if}
<section class="card">
  <div class="card-title">Connection</div>
  <div class="kv">
    <span>Host</span><span><span class="pill {store.online ? 'ok' : 'bad'}"><span class="dot"></span>{store.online ? 'Online' : 'Offline'}</span></span>
    <span>Connection</span><span>{store.transportLabel}</span>
    <span>Sync seq</span><span class="mono">{d.seq}</span>
    <span>Last message</span><span>{ago} ({store.messages} received)</span>
    <span>Model</span><span>{[
      `${d.rooms.length} ${d.rooms.length === 1 ? 'room' : 'rooms'}`,
      `${d.lights.length} ${d.lights.length === 1 ? 'light' : 'lights'}`,
      d.fans.length > 0 ? `${d.fans.length} ${d.fans.length === 1 ? 'fan' : 'fans'}` : '',
      d.locks.length > 0 ? `${d.locks.length} ${d.locks.length === 1 ? 'lock' : 'locks'}` : '',
      d.covers.length > 0 ? `${d.covers.length} ${d.covers.length === 1 ? 'shade' : 'shades'}` : '',
      `${d.scenes.length} ${d.scenes.length === 1 ? 'scene' : 'scenes'}`,
      `${d.media.length} media ${d.media.length === 1 ? 'room' : 'rooms'}`,
      `${d.thermostats.length} ${d.thermostats.length === 1 ? 'thermostat' : 'thermostats'}`,
      `${d.players.length} ${d.players.length === 1 ? 'player' : 'players'}`,
    ].filter(Boolean).join(', ')}</span>
  </div>
  <div class="seg">
    <button class="btn primary" onclick={() => store.refresh()}><Icon name="refresh" />Refresh from host</button>
    {#if store.hostState?.adminEnabled}
      <a class="btn" style="text-decoration:none" href="/admin/" target="_blank" rel="noopener" data-testid="status-open-admin"><Icon name="settings" />Open Admin &amp; Setup</a>
    {/if}
  </div>
</section>

<section class="card">
  <div class="card-title">Appearance</div>
  <div class="hint small">Glass keeps the frosted look; Studio uses crisp matte corners, a slim left icon rail (hold any icon for page names), left controls beside the floor plan, and light or charcoal dark surfaces.{hasServerDefaults && !hasLocalOverride && !ui.styleForced && !store.themeForced ? ` Following server default (${serverDefaultLabel}).` : ''}{ui.styleForced ? ' The address has ?style=, which wins for this page load.' : ''}{store.themeForced ? ' The address has ?theme=, which wins for this page load.' : ''}</div>
  <div class="seg" role="group" aria-label="Style">
    <button class="chip" data-testid="style-glass" class:active={ui.effectiveStyle === 'glass'} aria-pressed={ui.effectiveStyle === 'glass'} onclick={() => ui.setStyle('glass')}>Glass</button>
    <button class="chip" data-testid="style-studio" class:active={ui.effectiveStyle === 'studio'} aria-pressed={ui.effectiveStyle === 'studio'} onclick={() => ui.setStyle('studio')}>Studio</button>
  </div>
  <div class="seg" role="group" aria-label="Color mode">
    <button class="chip" data-testid="theme-dark" class:active={store.theme === 'dark'} aria-pressed={store.theme === 'dark'} onclick={() => store.setTheme('dark')}>Dark</button>
    <button class="chip" data-testid="theme-light" class:active={store.theme === 'light'} aria-pressed={store.theme === 'light'} onclick={() => store.setTheme('light')}><Icon name="sun" size="sm" />Light</button>
  </div>
  {#if hasServerDefaults && hasLocalOverride}
    <div class="seg">
      <button class="btn" data-testid="use-server-default" onclick={useServerDefault}>Use server default ({serverDefaultLabel})</button>
    </div>
  {/if}
  {#if native.supportsNav}
    <div class="card-title">iOS navigation</div>
    <div class="hint small">Native iOS uses the system tab bar and side strip. Panel navigation uses Floorboard's own navigation (the Studio left icon rail and clock header in Studio). Reloads the page when changed.{native.iosNavForced ? ' The address has ?iosnav=, which wins for this page load.' : ''}</div>
    <div class="seg" role="group" aria-label="iOS navigation">
      <button class="chip" data-testid="ios-nav-native" class:active={native.iosNavMode === 'native'} aria-pressed={native.iosNavMode === 'native'} onclick={() => native.setIosNavMode('native')}>Native iOS</button>
      <button class="chip" data-testid="ios-nav-panel" class:active={native.iosNavMode === 'panel'} aria-pressed={native.iosNavMode === 'panel'} onclick={() => native.setIosNavMode('panel')}>{ui.studio ? 'Studio rail' : 'Panel navigation'}</button>
    </div>
  {/if}
  <div class="card-title">Low-power mode</div>
  <div class="hint small">Plain dim instead of blur behind popups, no animation. Automatic when the browser prefers reduced motion ({ui.lowPower ? 'on now' : 'off now'}).</div>
  <div class="seg" role="group" aria-label="Low-power mode">
    {#each [['auto', 'Automatic'], ['on', 'Always on'], ['off', 'Always off']] as const as [v, label] (v)}
      <button class="chip" class:active={ui.lowPowerSetting === v} aria-pressed={ui.lowPowerSetting === v} onclick={() => ui.setLowPower(v)}>{label}</button>
    {/each}
  </div>
</section>

{#if !ui.studioShell}
<section class="card" data-testid="layout-card">
  {#if !ui.nativeNav}
  <div class="card-title">Tablet layout</div>
  <div class="hint small">For tablet-size screens (this screen: {ui.form}). Sidebar keeps the navigation on the left. Top bar and Bottom bar put it in a bar with your favourites, and show a selected room's controls next to the plan instead of in a popup. Kept on this device.{ui.layoutForced ? ' The address has ?layout=, which wins for this page load.' : ''}</div>
  <div class="seg" role="group" aria-label="Tablet layout">
    {#each LAYOUTS as [v, label] (v)}<button class="chip" class:active={ui.tablet.layout === v} aria-pressed={ui.tablet.layout === v} onclick={() => ui.setTablet({ layout: v })}>{label}</button>{/each}
  </div>
  {:else}<div class="card-title">Home screen</div>{/if}
  <div class="card-title">Side panel when no room is selected</div>
  <div class="hint small">Auto shows the music while something plays, else the weather.</div>
  <div class="seg" role="group" aria-label="Side panel when no room is selected">
    {#each PANELS as [v, label] (v)}<button class="chip" class:active={ui.tablet.sidePanel === v} aria-pressed={ui.tablet.sidePanel === v} onclick={() => ui.setTablet({ sidePanel: v })}>{label}</button>{/each}
  </div>
</section>
{/if}

<section class="card" data-testid="floorplan-card">
  <div class="card-title">Floor plan</div>
  <div class="hint small">Temperature on floor plan. Kept on this device.</div>
  <div class="seg" role="group" aria-label="Temperature on floor plan">
    {#each TEMPS as [v, label] (v)}<button class="chip" data-testid="fp-temp-{v}" class:active={ui.fpTemp === v} aria-pressed={ui.fpTemp === v} onclick={() => ui.setFpTemp(v)}>{label}</button>{/each}
  </div>
  <div class="seg"><button class="btn" data-testid="status-edit-floorplan" onclick={editPlan}><Icon name="edit" />Edit floor plan</button></div>
</section>
</div>

{#snippet toggle(label: string, checked: boolean, onchange: () => void, disabled = false)}
  <div class="wrow"><span class="grow">{label}</span><Switch {label} {checked} {onchange} {disabled} /></div>
{/snippet}
<div class="fpane">
<section class="card" data-testid="wall-card">
  <div class="card-title">Wall display</div>
  <div class="hint small">For a panel that is always on. Kept on this device. The first touch only wakes the screen, and the clock never covers an alarm that needs attention or an open keypad, lock or garage door.</div>
  {@render toggle('Clock screensaver', wall.prefs.enabled, () => wall.set({ enabled: !wall.prefs.enabled }))}
  {#if wall.prefs.enabled}
    <div class="hint small">Start after</div>
    <div class="seg" role="group" aria-label="Start the screensaver after">
      {#each IDLE_CHOICES as m (m)}<button class="chip" data-testid="wall-idle-{m}" class:active={wall.prefs.idleMinutes === m} aria-pressed={wall.prefs.idleMinutes === m} onclick={() => wall.set({ idleMinutes: m })}>{m} min</button>{/each}
    </div>
  {/if}
  {@render toggle('Show weather', wall.prefs.showWeather, () => wall.set({ showWeather: !wall.prefs.showWeather }))}
  {@render toggle('Show now playing', wall.prefs.showMedia, () => wall.set({ showMedia: !wall.prefs.showMedia }))}
  <div class="seg"><button class="btn" data-testid="wall-preview" disabled={wall.blocked} onclick={() => wall.show()}><Icon name="clock" />Preview screensaver</button></div>

  <div class="card-title">Night dim</div>
  <div class="hint small">A browser cannot change the screen's backlight, so this lays a dark layer over the panel. It is lighter while you use the panel and goes away during an alarm.</div>
  {@render toggle('Dim at night', wall.prefs.dimEnabled, () => wall.set({ dimEnabled: !wall.prefs.dimEnabled }))}
  {#if wall.prefs.dimEnabled}
    <div class="times">
      <label>From <input type="time" data-testid="wall-dim-start" value={wall.prefs.dimStart} onchange={(e) => setDimTime(e, 'dimStart')} /></label>
      <label>To <input type="time" data-testid="wall-dim-end" value={wall.prefs.dimEnd} onchange={(e) => setDimTime(e, 'dimEnd')} /></label>
    </div>
    <div class="wrow"><span>Dim level</span><Slider label="Dim level" value={(wall.prefs.dimOpacity - DIM_MIN) / (DIM_MAX - DIM_MIN)} onchange={(v, final) => wall.set({ dimOpacity: Math.round((DIM_MIN + v * (DIM_MAX - DIM_MIN)) * 100) / 100 }, final)} /><span class="pct">{Math.round(wall.prefs.dimOpacity * 100)}%</span></div>
  {/if}

  <div class="card-title">Settings lock</div>
  {@render toggle('Lock settings behind the action PIN', wall.prefs.lockSettings, () => wall.set({ lockSettings: !wall.prefs.lockSettings }), !hasPin && !wall.prefs.lockSettings)}
  <div class="hint small" data-testid="wall-lock-note">{#if !hasPin}No action PIN is set on the host, so there is nothing to lock with. Set one in Admin first. {/if}Covers this page and floor plan editing. They lock again when the screensaver starts and after 10 minutes without a touch. This keeps guests and children out of the settings; it is not strong security, because anyone who can clear this browser's data can remove it.</div>
</section>

<section class="card" data-testid="favourites-card">
  <div class="card-title">Favourites</div>
  <div class="hint small">Quick actions for the bar of the tablet layouts and the Home page on phones. Kept on this device ({favourites.list.length} chosen).</div>
  <FavouritesEditor />
</section>

{#if typeof app?.openSetup === 'function'}
<section class="card" data-testid="app-card">
  <div class="card-title">App</div>
  <div class="hint small">The server this app shows.{appInfo ? ' Version ' + appInfo + '.' : ''}</div>
  <div class="seg"><button class="btn" data-testid="change-server" onclick={() => app?.openSetup?.()}><Icon name="refresh" />Change server</button></div>
</section>
{/if}

<section class="card">
  <div class="card-title">Recent errors and notes</div>
  <div class="log">{#if store.errors.length === 0 && store.notes.length === 0}Nothing to report.{:else}{[...store.errors, ...store.notes].join('\n')}{/if}</div>
</section>
</div>
{/if}
</div>

<style>
  .wrow { display: flex; align-items: center; gap: var(--s3); min-height: 48px; }
  .pct { width: 44px; text-align: right; font-variant-numeric: tabular-nums; }
  .times { display: flex; flex-wrap: wrap; gap: var(--s4); }
  .times label { display: flex; align-items: center; gap: var(--s2); }
  .times input { min-height: 48px; padding: 0 12px; border: 0; border-radius: var(--r-btn); background: var(--input); color: var(--ink); font: inherit; }
</style>
