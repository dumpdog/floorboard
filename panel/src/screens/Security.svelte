<script lang="ts">
  // Security page: alarm panels, camera grid with refreshing snapshots, zone sensors. Cameras and the alarm come from the host (docs/SECURITY-CONTRACT.md).
  import { onMount } from 'svelte';
  import Icon from '../components/Icon.svelte';
  import LockTile from '../components/LockTile.svelte';
  import FloorPlanView from '../lib/floorplan/FloorPlanView.svelte';
  import FloorIndicator from '../lib/floorplan/FloorIndicator.svelte';
  import { floorplan } from '../lib/floorplan/floorplan.svelte';
  import { indicatorItems, type Dir } from '../lib/floorplan/floors';
  import { matchAll, openingTarget } from '../lib/floorplan/match';
  import { agoText, anyArmed, matchSensor, motionRoomIds, openingState, placedRooms, roomPolygons, stateWord, TYPE_LABEL, type RoomPoly } from '../lib/floorplan/openings';
  import { native, foldBox } from '../lib/native.svelte';
  import { store } from '../lib/store.svelte';
  import { ui } from '../lib/ui.svelte';
  import { alarmLook, detectionText, detectionViews, modeLabel, needsCode, orderedModes, RECENT_DETECTION_MS, sensorIcon, sensorLoud, sensorState, snapshotInterval, snapshotSrc, sortSensors } from '../lib/security';

  const d = $derived(store.data);
  const roomName = (id: number) => d.rooms.find((r) => r.id === id)?.name ?? '';
  const sensors = $derived(sortSensors(d.sensors, roomName));
  // ---- floor plan: doors and windows with their sensors, motion in rooms ----
  const doc = $derived(floorplan.doc);
  const floor = $derived(doc?.floors.find((f) => f.id === floorplan.floorId) ?? doc?.floors[0]);
  const m = $derived(doc ? matchAll(doc, d) : null);
  const multi = $derived((doc?.floors.length ?? 0) > 1);
  const showPlan = $derived(!!doc && !!floor && (d.sensors.length > 0 || (doc.openings?.length ?? 0) > 0));
  const items = $derived(doc && floor ? indicatorItems(doc.floors, floor.id, new Set()) : []);
  const motion = $derived(motionRoomIds(d.sensors, (id) => roomName(id) === 'Unassigned'));
  const armed = $derived(anyArmed(d.alarms));
  const polys = $derived.by(() => {
    const out: Record<string, RoomPoly[]> = {};
    if (!doc || !m) return out;
    for (const f of doc.floors) { const svg = floorplan.svgs[f.svg]; if (svg !== undefined) out[f.id] = roomPolygons(svg, m.rooms, f.id, doc.floors[0].id); }
    return out;
  });
  /** sensors without a Home Assistant area: the plan room of the door or window they are placed on */
  const placed = $derived(doc ? placedRooms(doc.openings ?? [], d.sensors, polys, doc.floors[0].id) : new Map<number, string>());
  const roomOf = (s: { id: number; roomId: number }): string => { const n = roomName(s.roomId); return n && n !== 'Unassigned' ? n : (placed.get(s.id) ?? n); };
  let fpBox: HTMLElement | undefined = $state();
  let pop = $state<{ index: number; x: number; y: number } | null>(null);
  let nowMs = $state(Date.now());
  const popOpening = $derived(pop && doc ? doc.openings?.[pop.index] : undefined);
  const popSensor = $derived(popOpening ? matchSensor(popOpening, d.sensors) : undefined);
  const popState = $derived(popOpening ? openingState(popOpening, popSensor, armed) : 'unlinked');
  const popRoom = $derived.by(() => {
    const o = popOpening; if (!o || !doc) return '';
    if (popSensor) { const n = roomName(popSensor.roomId); if (n && n !== 'Unassigned') return n; }
    const near = (polys[o.floorId] ?? []); const p = placedRooms([o], popSensor ? [popSensor] : [], { [o.floorId]: near }, doc.floors[0].id);
    return (popSensor && p.get(popSensor.id)) || '';
  });
  const popStateText = $derived.by(() => {
    if (!popOpening) return '';
    const ago = popSensor && popSensor.changed && popState !== 'offline' ? agoText(popSensor.changed, nowMs) : '';
    return stateWord(popState, popOpening) + (ago ? (ago === 'just now' ? ' just now' : ' for ' + ago.replace(/ ago$/, '')) : '');
  });
  function openingTap(index: number, at: { x: number; y: number }) {
    const o = doc?.openings?.[index], linked = o ? openingTarget(o, d) : null;
    if (linked) { pop = null; ui.open(linked); return; }   // a garage door, gate or shade, or a door with a lock: its controls
    const r = fpBox?.getBoundingClientRect(); if (!r) return;
    nowMs = Date.now();
    pop = { index, x: Math.min(Math.max(at.x - r.left, 130), Math.max(130, r.width - 130)), y: at.y - r.top };
  }
  // the popover takes the focus, Escape closes it, and focus goes back to the opening it came from
  function popFocus(node: HTMLElement) {
    const back = document.activeElement as HTMLElement | null;
    node.focus({ preventScroll: true });
    return { destroy() { if (node.contains(document.activeElement) || document.activeElement === document.body) back?.focus?.({ preventScroll: true }); } };
  }
  function onkey(e: KeyboardEvent) { if (e.key === 'Escape' && pop && !ui.popup) pop = null; }
  function goFloor(id: string) { if (floorplan.setFloor(id)) pop = null; }
  function step(dir: Dir) { const n = floorplan.neighbour(dir); if (n) goFloor(n.id); }
  const canGo = $derived({ up: !!floorplan.neighbour('up'), down: !!floorplan.neighbour('down') });
  const lead = $derived(d.alarms.length > 0 || d.locks.length > 0);
  const nothing = $derived(d.alarms.length === 0 && d.locks.length === 0 && d.cameras.length === 0 && d.sensors.length === 0);

  // Snapshot refresh: only while this screen is mounted and the page is visible; slower in low-power mode.
  let pageVisible = $state(typeof document === 'undefined' || document.visibilityState !== 'hidden');
  let stamp = $state(Date.now());
  onMount(() => {
    void floorplan.load();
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

<svelte:window onkeydown={onkey} />

{#snippet cameras()}
  <section aria-label="Cameras">
    <h2 class="sh">Cameras</h2>
    {#if d.cameras.length === 0}
      <div class="hint small pad">No cameras yet. Add a camera integration such as UniFi Protect in Home Assistant.</div>
    {:else}
      <div class="cams">
        {#each d.cameras as c (c.id)}
          {@const seen = c.online ? detectionViews(c.detections, stamp, RECENT_DETECTION_MS) : []}
          <button class="cam" data-testid="camera-tile" aria-label="{c.name} live view{seen.length > 0 ? ', ' + detectionText(seen) : ''}" disabled={!c.online} onclick={() => ui.open({ t: 'camera', id: c.id })}>
            <div class="pic">
              {#if c.online && !broken[c.id]}
                <img src={snapshotSrc(c.snapshotUrl, stamp)} alt="" onload={() => { broken[c.id] = false; }} onerror={() => { broken[c.id] = true; }} />
              {:else}
                <div class="ph"><Icon name="camera" size="lg" /><span class="small">{c.online ? 'No picture' : 'Offline'}</span></div>
              {/if}
              {#if seen.length > 0}
                <div class="dets" data-testid="camera-detections">{#each seen as v (v.type)}<span class="det" class:on={v.on}><Icon name={v.icon} size="sm" />{v.label}<span class="dw">{v.when}</span></span>{/each}</div>
              {/if}
            </div>
            <div class="cap"><b>{c.name}</b><span class="hint small">{roomName(c.roomId)}</span></div>
          </button>
        {/each}
      </div>
    {/if}
  </section>
{/snippet}

<div class="page-head"><h1>Security</h1></div>

{#if !d.loaded}
  <div class="card empty">Loading the house from the host...</div>
{:else if nothing}
  <div class="card help" data-testid="security-empty">
    <div class="card-title"><Icon name="shield" /> Nothing to show yet</div>
    <p>The Security page lists the alarm panel, door locks, cameras and door, window, motion and smoke sensors that Home Assistant knows about.</p>
    <ul>
      <li><b>Cameras</b>: add a camera integration such as UniFi Protect.</li>
      <li><b>Alarm</b>: add an alarm panel integration such as Elk (M1). It appears as an alarm control panel.</li>
      <li><b>Locks</b>: add a door lock integration. Unlocking from the panel is off until you allow it in Admin.</li>
      <li><b>Sensors</b>: door, window, motion and smoke sensors from the same integrations.</li>
      <li>Give each device an <b>area</b> in Home Assistant so it shows under the right room. Then press Refresh on the Status page, or reload.</li>
    </ul>
  </div>
{:else}
  <!-- with a fold: alarm and locks on the first page (the cameras in a home without them), the rest on the second -->
  <div class="fold2" use:foldBox={{ fold: native.fold }}>
  <div class="fpane">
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

  {#if d.locks.length > 0}
    <section aria-label="Locks" data-testid="security-locks">
      <h2 class="sh">Locks</h2>
      <div class="sens">{#each d.locks as l (l.id)}<LockTile lock={l} sub={roomName(l.roomId)} />{/each}</div>
    </section>
  {/if}

  {#if !lead}{@render cameras()}{/if}
  </div>
  <div class="fpane">
  {#if lead}{@render cameras()}{/if}

  {#if showPlan && doc && floor}
    <section aria-label="Floor plan" data-testid="security-plan">
      <h2 class="sh">Floor plan</h2>
      <div class="legend hint small" aria-hidden="true">
        <span><i class="lg closed"></i>Closed</span><span><i class="lg open"></i>Open</span><span><i class="lg armed"></i>Open while armed</span><span><i class="lg off"></i>Offline</span><span><i class="lg none"></i>No sensor</span>
      </div>
      <div class="fpbox" bind:this={fpBox}>
        {#if floorplan.svgs[floor.svg] === undefined}
          <div class="ph2 hint">{floorplan.error || 'Loading ' + floor.name + '...'}</div>
        {:else}
          {#key floor.id}
            <FloorPlanView {floor} svgText={floorplan.svgs[floor.svg]} data={d} rooms={m?.rooms ?? []} devices={[]} openings={doc.openings ?? []} openingMode="security"
              motionRooms={motion} onopening={openingTap} onempty={() => { pop = null; }} onswipe={multi ? step : undefined} {canGo} />
          {/key}
        {/if}
        {#if multi}<div class="indwrap"><FloorIndicator {items} onpick={goFloor} /></div>{/if}
        {#if pop && popOpening}
          <div class="pop glass-flat" role="dialog" aria-label="Opening" data-testid="opening-popover" tabindex="-1" use:popFocus style="left: {pop.x}px; top: {pop.y}px">
            <button class="x" aria-label="Close" onclick={() => { pop = null; }}><Icon name="close" size="sm" /></button>
            <b>{popOpening.label || popSensor?.name || popOpening.sensor || TYPE_LABEL[popOpening.type]}</b>
            <span class="pst st-{popState}">{popStateText}</span>
            <span class="hint small">{TYPE_LABEL[popOpening.type]}{popRoom ? ' · ' + popRoom : ''}</span>
          </div>
        {/if}
      </div>
    </section>
  {/if}

  <section aria-label="Sensors">
    <h2 class="sh">Sensors</h2>
    {#if sensors.length === 0}
      <div class="hint small pad">No door, window, motion or smoke sensors yet. They come from the same integrations; give them an area in Home Assistant.</div>
    {:else}
      <div class="sens">
        {#each sensors as s (s.id)}
          <div class="sen glass-flat" class:active={s.online && s.on} class:loud={s.online && s.on && sensorLoud(s)} class:off={!s.online} data-testid="sensor-row">
            <Icon name={sensorIcon(s.class)} />
            <span class="sname"><b title={s.name}>{s.name}</b><span class="hint small">{roomOf(s)}</span></span>
            <span class="sword">{sensorState(s)}</span>
          </div>
        {/each}
      </div>
    {/if}
  </section>
  </div>
  </div>
{/if}

<style>
  .alarms { display: flex; gap: var(--s4); flex-wrap: wrap; }
  .alarm { flex: 1 1 min(380px, 100%); min-width: 0; max-width: 560px; --tone: var(--muted); }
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
  /* every block stays inside the content width: grid items may shrink (min-width 0) and a track never asks for more room than the grid has (min(..., 100%)) */
  section { min-width: 0; max-width: 100%; }
  .cams { display: grid; grid-template-columns: repeat(auto-fill, minmax(min(250px, 100%), 1fr)); gap: var(--s3); }
  .cam { min-width: 0; }
  .cam { border: 0; padding: 0; border-radius: 20px; overflow: hidden; background: var(--glass-1); box-shadow: inset 0 0 0 1px var(--glass-edge); color: var(--ink); cursor: pointer; text-align: left; display: flex; flex-direction: column; transition: transform .2s var(--spring); }
  .cam:active { transform: scale(.97); }
  .cam:disabled { opacity: .6; cursor: default; }
  .pic { position: relative; aspect-ratio: 16 / 9; background: #0d1114; display: grid; place-items: center; }
  /* over the picture, so the same dark badges in both themes; an active one is filled and says so */
  .dets { position: absolute; left: 8px; right: 8px; bottom: 8px; display: flex; flex-wrap: wrap; gap: 4px; }
  .det { display: inline-flex; align-items: center; gap: 4px; padding: 3px 8px; border-radius: 12px; background: rgba(10,12,14,.78); color: #fff; font-size: 12px; line-height: 18px; }
  .det.on { background: #ffc44d; color: #1b1400; font-weight: 600; }
  .dw { opacity: .85; font-weight: 400; }
  .pic img { width: 100%; height: 100%; object-fit: cover; display: block; }
  .ph { display: flex; flex-direction: column; align-items: center; gap: 4px; color: var(--muted); }
  .cap { display: flex; flex-direction: column; padding: 8px 14px 10px; min-height: 56px; }
  .cap b { font-weight: 500; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .sens { display: grid; grid-template-columns: repeat(auto-fill, minmax(min(280px, 100%), 1fr)); gap: var(--s2); }
  .sen { min-width: 0; display: flex; align-items: center; gap: var(--s3); min-height: 60px; padding: 6px var(--s4); border-radius: 18px; }
  .sname { flex: 1; min-width: 0; display: flex; flex-direction: column; }
  .sname b { font-weight: 400; line-height: 1.25; overflow-wrap: anywhere; }
  .sword { font-weight: 500; color: var(--muted); flex: none; white-space: nowrap; }
  .sen.active .sword, .sen.active :global(.icon) { color: var(--warn); }
  .sen.loud { background: var(--danger-soft); }
  .sen.loud .sword, .sen.loud :global(.icon) { color: var(--danger); }
  .sen.off { opacity: .5; }
  .legend { display: flex; flex-wrap: wrap; gap: 4px 16px; margin: -4px 4px 8px; }
  .legend span { display: inline-flex; align-items: center; gap: 6px; }
  .lg { width: 14px; height: 6px; border-radius: 3px; background: rgba(255,255,255,.5); display: inline-block; }
  .lg.closed { background: var(--ok); } .lg.open { background: var(--warn); } .lg.armed { background: var(--danger); } .lg.off { background: rgba(255,255,255,.3); }
  .fpbox { position: relative; display: flex; flex-direction: column; height: clamp(340px, 54vh, 700px); border-radius: 20px; overflow: hidden; background: var(--glass-1); box-shadow: inset 0 0 0 1px var(--glass-edge); }
  /* on one page of a fold the plan leaves room to scroll past it */
  :global(html[data-fold]) .fpane { container-type: size; }
  :global(html[data-fold]) .fpbox { height: 80cqh; min-height: 0; }
  .ph2 { margin: auto; }
  .indwrap { position: absolute; right: 10px; top: 50%; transform: translateY(-50%); z-index: 2; }
  .pop { position: absolute; z-index: 3; width: 240px; transform: translate(-50%, 12px); display: flex; flex-direction: column; gap: 2px; padding: 12px 14px; border-radius: 16px; background: var(--popup, #2f3438); box-shadow: inset 0 0 0 1px var(--glass-edge), 0 10px 30px rgba(0,0,0,.4); }
  .pop b { font-weight: 500; padding-right: 36px; min-height: 24px; }
  .pop .x { position: absolute; top: 2px; right: 2px; width: 44px; height: 44px; border: 0; border-radius: 22px; display: grid; place-items: center; padding: 0; background: none; color: var(--muted); cursor: pointer; }
  .pst { font-weight: 500; color: var(--ok); }
  .pst.st-open { color: var(--warn); } .pst.st-armed-open { color: var(--danger); } .pst.st-offline, .pst.st-unlinked { color: var(--muted); }
  @media (max-width: 640px) { .fpbox { height: 45vh; min-height: 280px; } }
  .help { max-width: 640px; }
  .help p, .help ul { margin: 0; color: var(--muted); }
  .help ul { padding-left: 20px; display: flex; flex-direction: column; gap: 6px; }
  .help b { color: var(--ink); font-weight: 500; }
  :global(html[data-theme="light"]) .lg:not(.closed):not(.open):not(.armed) { background: rgba(21,22,24,.45); }
  @media (prefers-reduced-motion: reduce) { .pulse .adot { animation: none; } }
</style>
