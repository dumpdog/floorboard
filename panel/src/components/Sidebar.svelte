<script lang="ts">
  import Icon from './Icon.svelte';
  import { store } from '../lib/store.svelte';
  import { alarmNavLabel, climateActiveKind, fmtTemp } from '../lib/model';
  import { securityLevel } from '../lib/security';
  import { navItems } from '../lib/nav';
  import WeatherChip from './WeatherChip.svelte';
  import TvAppIcon from './TvAppIcon.svelte';

  const d = $derived(store.data);
  const route = $derived(store.route);
  const active = $derived(route.page === 'room' || route.page === 'floorplan' ? 'home' : route.page);
  const now = $derived(new Date(store.tick));
  const time = $derived(now.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit', hour12: false }));
  const date = $derived(now.toLocaleDateString([], { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' }));
  const items = $derived(navItems(d));
  const secLevel = $derived(securityLevel(d.alarms));
  const secName = $derived(alarmNavLabel(d.alarms));
  const np = $derived(d.players.find((p) => p.online && p.state === 'playing' && p.title) ?? d.players.find((p) => p.online && p.state === 'paused' && p.title));
  const temps = $derived(d.thermostats.filter((t) => t.currentTemp !== null).slice(0, 4));
</script>

<aside class="side glass" aria-label="Navigation">
  <div class="clock" aria-label="Time">{time}</div>
  <div class="date">{date}</div>
  <nav class="nav" aria-label="Pages">
    {#each items as it (it.page)}
      <button class="nav-item" class:active={active === it.page} aria-current={active === it.page ? 'page' : undefined} aria-label={it.page === 'security' ? secName : undefined} onclick={() => store.go({ page: it.page })}><span>{it.label}</span>{#if it.page === 'security' && secLevel !== 'none'}<i class="secdot {secLevel}" data-testid="security-dot" aria-hidden="true"></i>{/if}<Icon name={it.icon} /></button>
    {/each}
  </nav>
  <div class="side-cards">
    {#if np && active !== 'media'}
      <button class="scard nowplaying" data-testid="side-now-playing" aria-label="Now playing: {np.title}. Open Media" onclick={() => store.go({ page: 'media' })}>
        <span class="t"><b>{np.title}</b><i>{np.artist || np.name}</i></span>
        <span class="round-art">{#if np.artUrl}<img src={store.artSrc(np.artUrl)} alt="" />{:else if np.appId?.trim() || np.appName?.trim()}<TvAppIcon appId={np.appId} appName={np.appName} />{:else}<Icon name="media" size="sm" />{/if}</span>
      </button>
    {/if}
    <WeatherChip />
  </div>
  {#if temps.length > 0}
    <div class="side-info">
      {#each temps as t (t.id)}
        {@const run = t.action ? climateActiveKind(t) : 'idle'}
        <div class="line"><span class="k">{t.name}</span>{#if run === 'heating' || run === 'cooling'}<span class="run {run}" role="img" aria-label={run === 'heating' ? 'Heating' : 'Cooling'}><Icon name={run === 'heating' ? 'flame' : 'snowflake'} size="sm" /></span>{/if}<span class="v">{fmtTemp(t.currentTemp, t.units)}</span></div>
      {/each}
    </div>
  {/if}
  <div class="wave" aria-hidden="true">
    <svg class="slow" viewBox="0 0 1200 90" preserveAspectRatio="none"><defs><linearGradient id="wg2" x1="0" x2="1"><stop offset="0" stop-color="#4fd8ff" /><stop offset=".5" stop-color="#66d99a" /><stop offset="1" stop-color="#4fd8ff" /></linearGradient></defs>
      <path d="M0 62 C100 40 200 40 300 62 S500 84 600 62 S800 40 900 62 S1100 84 1200 62" fill="none" stroke="url(#wg2)" stroke-width="2" /></svg>
    <svg viewBox="0 0 1200 90" preserveAspectRatio="none"><defs><linearGradient id="wg1" x1="0" x2="1"><stop offset="0" stop-color="#66d99a" /><stop offset=".5" stop-color="#4fd8ff" /><stop offset="1" stop-color="#66d99a" /></linearGradient></defs>
      <path d="M0 70 C100 52 200 52 300 70 S500 88 600 70 S800 52 900 70 S1100 88 1200 70" fill="none" stroke="url(#wg1)" stroke-width="2.5" /></svg>
  </div>
</aside>
<style>
  .run { flex: none; align-self: center; display: inline-flex; }
  .run :global(.icon) { width: 14px; height: 14px; }
  .run.heating { color: #ffab40; }
  .run.cooling { color: #4fc3f7; }
</style>
