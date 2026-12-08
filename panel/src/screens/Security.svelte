<script lang="ts">
  // Security page: alarm panels, camera grid with refreshing snapshots, zone sensors. Cameras and the alarm come from the host (docs/SECURITY-CONTRACT.md).
  import { onMount } from 'svelte';
  import Icon from '../components/Icon.svelte';
  import { store } from '../lib/store.svelte';
  import { ui } from '../lib/ui.svelte';
  import { alarmLook, modeLabel, needsCode, orderedModes, sensorIcon, sensorLoud, sensorState, snapshotInterval, snapshotSrc, sortSensors } from '../lib/security';

  const d = $derived(store.data);
  const roomName = (id: number) => d.rooms.find((r) => r.id === id)?.name ?? '';
  const sensors = $derived(sortSensors(d.sensors, roomName));
  const nothing = $derived(d.alarms.length === 0 && d.cameras.length === 0 && d.sensors.length === 0);

  // Snapshot refresh: only while this screen is mounted and the page is visible; slower in low-power mode.
  let pageVisible = $state(typeof document === 'undefined' || document.visibilityState !== 'hidden');
  let stamp = $state(Date.now());
  onMount(() => {
    const vis = () => { pageVisible = document.visibilityState !== 'hidden'; if (pageVisible) stamp = Date.now(); };
    document.addEventListener('visibilitychange', vis);
    return () => document.removeEventListener('visibilitychange', vis);
  });
  $effect(() => {
    const ms = snapshotInterval({ screenActive: true, pageVisible, lowPower: ui.lowPower });
    if (ms === null) return;
    const t = setInterval(() => { stamp = Date.now(); }, ms);
    return () => clearInterval(t);
  });
  // A picture that failed to load shows the placeholder until the next one succeeds.
  let broken: Record<number, boolean> = $state({});

  let busyAlarm: number | null = $state(null);
  let alarmErr: Record<number, string> = $state({});
  async function arm(id: number, mode: string): Promise<void> {
    const a = d.alarms.find((x) => x.id === id); if (!a) return;
    alarmErr[id] = '';
    if (needsCode(a, 'arm')) { ui.open({ t: 'keypad', alarmId: id, action: 'arm', mode }); return; }
    busyAlarm = id;
    try { await store.alarmArm(id, mode); } catch (e) { alarmErr[id] = e instanceof Error ? e.message : String(e); } finally { busyAlarm = null; }
  }
  async function disarm(id: number): Promise<void> {
    const a = d.alarms.find((x) => x.id === id); if (!a) return;
    alarmErr[id] = '';
    if (needsCode(a, 'disarm')) { ui.open({ t: 'keypad', alarmId: id, action: 'disarm' }); return; }
    busyAlarm = id;
    try { await store.alarmDisarm(id); } catch (e) { alarmErr[id] = e instanceof Error ? e.message : String(e); } finally { busyAlarm = null; }
  }
</script>

<div class="page-head"><h1>Security</h1></div>

{#if !d.loaded}
  <div class="card empty">Loading the house from the host...</div>
{:else if nothing}
  <div class="card help" data-testid="security-empty">
    <div class="card-title"><Icon name="shield" /> Nothing to show yet</div>
    <p>The Security page lists the alarm panel, cameras and door, window, motion and smoke sensors that Home Assistant knows about.</p>
    <ul>
      <li><b>Cameras</b>: add a camera integration such as UniFi Protect.</li>
      <li><b>Alarm</b>: add an alarm panel integration such as Elk (M1). It appears as an alarm control panel.</li>
      <li><b>Sensors</b>: door, window, motion and smoke sensors from the same integrations.</li>
      <li>Give each device an <b>area</b> in Home Assistant so it shows under the right room. Then press Refresh on the Status page, or reload.</li>
    </ul>
  </div>
{:else}
  {#if d.alarms.length > 0}
    <section class="alarms" aria-label="Alarm">
      {#each d.alarms as a (a.id)}
        {@const look = alarmLook(a.state, a.online)}
        {@const modes = orderedModes(a.modes)}
        <div class="card alarm {look.tone}" data-testid="alarm-card" aria-label={a.name}>
          <div class="ahead"><Icon name="shield" /><span class="aname">{a.name}</span>{#if roomName(a.roomId)}<span class="hint small">{roomName(a.roomId)}</span>{/if}</div>
          <div class="astate" class:pulse={look.busy} data-testid="alarm-state"><i class="adot"></i>{look.label}</div>
          <div class="hint small by">{#if a.changedBy}Changed by {a.changedBy}{:else}&nbsp;{/if}</div>
          <div class="seg">
            {#if look.canDisarm}
              <button class="btn primary big grow" disabled={!store.online || !a.online || busyAlarm === a.id} onclick={() => disarm(a.id)}>Disarm</button>
            {/if}
            {#if !look.armed && !look.busy && look.tone !== 'bad'}
              {#each modes as m (m)}
                <button class="btn big grow" disabled={!store.online || !a.online || busyAlarm === a.id} onclick={() => arm(a.id, m)}>{modeLabel(m)}</button>
              {/each}
            {/if}
          </div>
          <div class="err" role="alert">{alarmErr[a.id] ?? ''}</div>
        </div>
      {/each}
    </section>
  {/if}

  <section aria-label="Cameras">
    <h2 class="sh">Cameras</h2>
    {#if d.cameras.length === 0}
      <div class="hint small pad">No cameras yet. Add a camera integration such as UniFi Protect in Home Assistant.</div>
    {:else}
      <div class="cams">
        {#each d.cameras as c (c.id)}
          <button class="cam" data-testid="camera-tile" aria-label="{c.name} live view" disabled={!c.online} onclick={() => ui.open({ t: 'camera', id: c.id })}>
            <div class="pic">
              {#if c.online && !broken[c.id]}
                <img src={snapshotSrc(c.snapshotUrl, stamp)} alt="" onload={() => { broken[c.id] = false; }} onerror={() => { broken[c.id] = true; }} />
              {:else}
                <div class="ph"><Icon name="camera" size="lg" /><span class="small">{c.online ? 'No picture' : 'Offline'}</span></div>
              {/if}
            </div>
            <div class="cap"><b>{c.name}</b><span class="hint small">{roomName(c.roomId)}</span></div>
          </button>
        {/each}
      </div>
    {/if}
  </section>

  <section aria-label="Sensors">
    <h2 class="sh">Sensors</h2>
    {#if sensors.length === 0}
      <div class="hint small pad">No door, window, motion or smoke sensors yet. They come from the same integrations; give them an area in Home Assistant.</div>
    {:else}
      <div class="sens">
        {#each sensors as s (s.id)}
          <div class="sen glass-flat" class:active={s.online && s.on} class:loud={s.online && s.on && sensorLoud(s)} class:off={!s.online} data-testid="sensor-row">
            <Icon name={sensorIcon(s.class)} />
            <span class="sname"><b>{s.name}</b><span class="hint small">{roomName(s.roomId)}</span></span>
            <span class="sword">{sensorState(s)}</span>
          </div>
        {/each}
      </div>
    {/if}
  </section>
{/if}

<style>
  .alarms { display: flex; gap: var(--s4); flex-wrap: wrap; }
  .alarm { flex: 1 1 380px; max-width: 560px; --tone: var(--muted); }
  .alarm.ok { --tone: var(--ok); } .alarm.accent { --tone: var(--glow); } .alarm.warn { --tone: var(--warn); } .alarm.bad { --tone: var(--danger); }
  .alarm.bad { box-shadow: inset 0 0 0 2px var(--danger); background: var(--danger-soft); }
  .ahead { display: flex; align-items: center; gap: var(--s3); }
  .aname { font-size: var(--fs-head); font-weight: 500; }
  .astate { display: flex; align-items: center; gap: 14px; font-size: 40px; font-weight: 300; color: var(--tone); line-height: 1.1; }
  .adot { width: 14px; height: 14px; border-radius: 50%; background: var(--tone); flex: none; }
  .pulse .adot { animation: pulse 1.4s ease-in-out infinite; }
  @keyframes pulse { 50% { opacity: .3; } }
  .by { min-height: 20px; }
  .err { min-height: 20px; color: var(--danger); font-size: var(--fs-small); }
  .sh { font-size: var(--fs-head); font-weight: 500; margin: 0 0 var(--s3); }
  .pad { padding: 0 4px; }
  .cams { display: grid; grid-template-columns: repeat(auto-fill, minmax(250px, 1fr)); gap: var(--s3); }
  .cam { border: 0; padding: 0; border-radius: 20px; overflow: hidden; background: var(--glass-1); box-shadow: inset 0 0 0 1px var(--glass-edge); color: var(--ink); cursor: pointer; text-align: left; display: flex; flex-direction: column; transition: transform .2s var(--spring); }
  .cam:active { transform: scale(.97); }
  .cam:disabled { opacity: .6; cursor: default; }
  .pic { aspect-ratio: 16 / 9; background: #0d1114; display: grid; place-items: center; }
  .pic img { width: 100%; height: 100%; object-fit: cover; display: block; }
  .ph { display: flex; flex-direction: column; align-items: center; gap: 4px; color: var(--muted); }
  .cap { display: flex; flex-direction: column; padding: 8px 14px 10px; min-height: 56px; }
  .cap b { font-weight: 500; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .sens { display: grid; grid-template-columns: repeat(auto-fill, minmax(280px, 1fr)); gap: var(--s2); }
  .sen { display: flex; align-items: center; gap: var(--s3); min-height: 60px; padding: 0 var(--s4); border-radius: 18px; }
  .sname { flex: 1; min-width: 0; display: flex; flex-direction: column; }
  .sname b { font-weight: 400; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .sword { font-weight: 500; color: var(--muted); }
  .sen.active .sword, .sen.active :global(.icon) { color: var(--warn); }
  .sen.loud { background: var(--danger-soft); }
  .sen.loud .sword, .sen.loud :global(.icon) { color: var(--danger); }
  .sen.off { opacity: .5; }
  .help { max-width: 640px; }
  .help p, .help ul { margin: 0; color: var(--muted); }
  .help ul { padding-left: 20px; display: flex; flex-direction: column; gap: 6px; }
  .help b { color: var(--ink); font-weight: 500; }
</style>
