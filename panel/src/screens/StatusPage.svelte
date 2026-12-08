<script lang="ts">
  import Icon from '../components/Icon.svelte';
  import { store } from '../lib/store.svelte';
  import { ui } from '../lib/ui.svelte';

  const d = $derived(store.data);
  const ago = $derived(store.lastMessageAt ? Math.max(0, Math.round((store.tick - store.lastMessageAt) / 1000)) + ' s ago' : 'never');
</script>

<div class="page-head"><h1>Status</h1></div>
<section class="card">
  <div class="card-title">Connection</div>
  <div class="kv">
    <span>Host</span><span><span class="pill {store.online ? 'ok' : 'bad'}"><span class="dot"></span>{store.online ? 'Online' : 'Offline'}</span></span>
    <span>Transport</span><span>{store.transportLabel}</span>
    <span>Sequence</span><span class="mono">{d.seq}</span>
    <span>Last message</span><span>{ago} ({store.messages} received)</span>
    <span>Model</span><span>{d.rooms.length} rooms, {d.lights.length} lights, {d.scenes.length} scenes, {d.media.length} media rooms, {d.thermostats.length} thermostats, {d.players.length} players</span>
  </div>
  <div class="seg"><button class="btn primary" onclick={() => store.refresh()}><Icon name="refresh" />Refresh from host</button></div>
</section>

<section class="card">
  <div class="card-title">Appearance</div>
  <div class="seg">
    <button class="chip" class:active={store.theme === 'dark'} onclick={() => store.setTheme('dark')}>Dark</button>
    <button class="chip" class:active={store.theme === 'light'} onclick={() => store.setTheme('light')}><Icon name="sun" size="sm" />Light</button>
  </div>
  <div class="card-title">Low-power mode</div>
  <div class="hint small">Plain dim instead of blur behind popups, no animation. Automatic when the browser prefers reduced motion ({ui.lowPower ? 'on now' : 'off now'}).</div>
  <div class="seg" role="group" aria-label="Low-power mode">
    {#each [['auto', 'Automatic'], ['on', 'Always on'], ['off', 'Always off']] as const as [v, label] (v)}
      <button class="chip" class:active={ui.lowPowerSetting === v} onclick={() => ui.setLowPower(v)}>{label}</button>
    {/each}
  </div>
</section>

<section class="card">
  <div class="card-title">Recent errors and notes</div>
  <div class="log">{#if store.errors.length === 0 && store.notes.length === 0}Nothing to report.{:else}{[...store.errors, ...store.notes].join('\n')}{/if}</div>
</section>
