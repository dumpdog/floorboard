<script lang="ts">
  import { onDestroy, onMount, untrack } from 'svelte';
  import Icon from '../components/Icon.svelte';
  import { store } from '../lib/store.svelte';
  import { ui } from '../lib/ui.svelte';
  import { wall } from '../lib/wall.svelte';
  import { floorplan } from '../lib/floorplan/floorplan.svelte';
  import FloorPlanView from '../lib/floorplan/FloorPlanView.svelte';
  import FloorIndicator from '../lib/floorplan/FloorIndicator.svelte';
  import { fly } from 'svelte/transition';
  import { floorSlideMs } from '../lib/motion';
  import { indicatorItems, litFloors, orderFloors, type Dir } from '../lib/floorplan/floors';
  import { matchAll, matchCover, matchLock, unplaced } from '../lib/floorplan/match';
  import { TYPE_LABEL } from '../lib/floorplan/openings';
  import { addDevice, addStripPoint, assignRoom, deleteDevice, isStripDevice, linkOpening, moveDevice, moveDevicePoint, removeStripPoint, serializeDoc, setDeviceIcon, stripPoints, unassignRoom } from '../lib/floorplan/edit';
  import type { DeviceKind } from '../lib/floorplan/types';
  import { coverIcon } from '../lib/covers';
  import { fanLight } from '../lib/model';

  const d = $derived(store.data);
  const doc = $derived(floorplan.doc);
  const floor = $derived(doc?.floors.find((f) => f.id === floorplan.floorId) ?? doc?.floors[0]);
  const m = $derived(doc ? matchAll(doc, d) : null);
  const free = $derived(doc && m ? unplaced(doc, d, m.devices) : null);
  const editing = $derived(floorplan.editing);
  const roomName = (id: number) => d.rooms.find((r) => r.id === id)?.name ?? '';
  let selDev = $state<number | null>(null);
  let selShape = $state<string | null>(null);
  let selOpen = $state<number | null>(null);   // a door or window, index in openings[]
  let note = $state('');
  // Add to plan filter: one kind at a time plus a name / room search, so the list stays short
  type AddKind = 'light' | 'fan' | 'shade' | 'lock' | 'media' | 'thermostat' | 'scene';
  let addKind = $state<AddKind>('light');
  let addQuery = $state('');
  const addMatch = (...parts: string[]) => { const q = addQuery.trim().toLowerCase(); return !q || parts.some((x) => (x ?? '').toLowerCase().includes(q)); };
  const addCounts = $derived(free ? { light: free.lights.length, fan: free.fans.length, shade: free.covers.length, lock: free.locks.length, media: free.media.length, thermostat: free.thermostats.length, scene: free.scenes.length } : { light: 0, fan: 0, shade: 0, lock: 0, media: 0, thermostat: 0, scene: 0 });
  // one view per floor (a floor that is sliding out is still mounted for a moment, so a single bind:this would lose the new one)
  let views = $state<Record<string, FloorPlanView | undefined>>({});
  const view = $derived(views[floorplan.floorId]);
  const multi = $derived((doc?.floors.length ?? 0) > 1);
  const items = $derived(doc && floor ? indicatorItems(doc.floors, floor.id, m ? litFloors(doc, m.rooms, m.devices, d) : new Set()) : []);
  const canGo = $derived({ up: !!floorplan.neighbour('up'), down: !!floorplan.neighbour('down') });
  let vwW = $state(1000);   // a narrow plan page keeps its fit area clear of the level indicator
  let label = $state('');
  let labelTimer: ReturnType<typeof setTimeout> | null = null;
  onMount(() => { void floorplan.load(); });

  function setEditing(on: boolean) {
    if (on && wall.locked) { store.go({ page: 'status' }); return; }   // editing is behind the settings lock: ask for the PIN there
    floorplan.editing = on; ui.close(); selDev = null; selShape = null; selOpen = null; note = '';
  }
  $effect(() => { void floorplan.editing; selDev = null; selShape = null; selOpen = null; note = ''; });

  /** Switch floor (indicator tap, swipe, keys, deep link): clears the selection and shows the floor name for 1.2 s. */
  function goFloor(id: string) {
    if (!floorplan.setFloor(id)) return;
    ui.close(); selDev = null; selShape = null; selOpen = null;
    const f = floorplan.doc?.floors.find((x) => x.id === id);
    label = f?.name ?? '';
    if (labelTimer) clearTimeout(labelTimer);
    labelTimer = setTimeout(() => { label = ''; }, 1200);
  }
  function step(dir: Dir) {
    const n = floorplan.neighbour(dir);
    if (n) goFloor(n.id); else view?.bounce(dir);
  }
  // Page Up / Down and the arrow keys change floor (not while typing, with a popup open or with a modifier held)
  function onkey(e: KeyboardEvent) {
    if (e.defaultPrevented || e.ctrlKey || e.metaKey || e.altKey || e.shiftKey || ui.popup || !multi) return;
    const el = e.target as HTMLElement | null;
    if (el?.closest('[role="slider"]')) return;
    if (el && (el.isContentEditable || /^(INPUT|TEXTAREA|SELECT)$/.test(el.tagName))) return;
    const dir: Dir | null = e.key === 'PageUp' || e.key === 'ArrowUp' ? 'up' : e.key === 'PageDown' || e.key === 'ArrowDown' ? 'down' : null;
    if (!dir) return;
    e.preventDefault(); step(dir);
  }
  // #/home?floor=<id>: open that floor (also when the hash changes while the plan is open)
  $effect(() => { const id = store.route.floor; if (id && floorplan.doc) untrack(() => goFloor(id)); });
  onDestroy(() => { if (labelTimer) clearTimeout(labelTimer); });
  function onroom(shapeId: string, room: { roomId: number | null } | undefined) {
    if (editing) { selShape = shapeId; selDev = null; selOpen = null; return; }
    if (room?.roomId != null) ui.openRoom(room.roomId);
  }
  function ondevice(index: number) {
    const dev = m?.devices.find((x) => x.index === index);
    if (!dev) return;
    if (editing) { selDev = index; selShape = null; selOpen = null; return; }
    if (dev.id === null) return;
    if (dev.map.kind === 'fan') {
      const fan = d.fans.find((f) => f.id === dev.id);
      const light = fan ? fanLight(d, fan, dev.map.light, dev.map.room) : undefined;
      ui.open({ t: 'fan', id: dev.id, lightId: light?.id ?? null });
    }
    else if (dev.map.kind === 'shade') ui.open({ t: 'cover', id: dev.id });
    else if (dev.map.kind === 'lock') ui.open({ t: 'lock', id: dev.id });   // never toggles from the plan
    else if (dev.map.kind === 'media') ui.open({ t: 'media', id: dev.id });
    else if (dev.map.kind === 'thermostat') ui.open({ t: 'thermostat', id: dev.id });
    else if (!store.online) return;
    else if (dev.map.kind === 'light') store.toggleLight(dev.id);
    else if (dev.map.kind === 'scene') { if (!store.tapScene(dev.id)) ui.open({ t: 'scenes' }); }   // a marker has no room to ask: the popup does
  }
  function onlong(index: number) {
    const dev = m?.devices.find((x) => x.index === index);
    if (dev?.map.kind === 'light' && dev.id !== null) ui.open({ t: 'light', id: dev.id });
  }
  function onmove(index: number, x: number, y: number) { if (doc) floorplan.set(moveDevice(doc, index, x, y)); }
  function onmovepoint(index: number, ptIndex: number, x: number, y: number) { if (doc) floorplan.set(moveDevicePoint(doc, index, ptIndex, x, y)); }

  // ---- edit actions ----
  function place(kind: DeviceKind, name: string, room?: string) {
    if (!doc || !floor) return;
    const c = view?.centerSvg() ?? { x: 500, y: 320 };
    floorplan.set(addDevice(doc, { kind, name, ...(room ? { room } : {}), x: Math.round(c.x), y: Math.round(c.y), floorId: floor.id }));
    selDev = doc.devices.length; selShape = null; selOpen = null;
  }
  function removeSel() { if (doc && selDev !== null) { floorplan.set(deleteDevice(doc, selDev)); selDev = null; } }
  function assign(name: string) { if (doc && floor && selShape && !selShape.startsWith('poly:')) floorplan.set(assignRoom(doc, floor.id, selShape, name)); }
  function unassign() { if (doc && floor && selShape) floorplan.set(unassignRoom(doc, floor.id, selShape)); }
  const shapeRoom = $derived(m && floor ? m.rooms.find((r) => (r.map.floorId ?? floor.id) === floor.id && r.map.svgId === selShape)?.map.roomName ?? '' : '');

  async function exportJson() {
    if (!doc) return;
    const text = serializeDoc(doc);
    let copied = false;
    try { await navigator.clipboard.writeText(text); copied = true; } catch {
      try { const ta = document.createElement('textarea'); ta.value = text; document.body.appendChild(ta); ta.select(); copied = document.execCommand('copy'); ta.remove(); } catch { /* ignore */ }
    }
    try {
      const a = document.createElement('a');
      a.href = URL.createObjectURL(new Blob([text], { type: 'application/json' })); a.download = 'floorplan.json';
      document.body.appendChild(a); a.click(); a.remove();
    } catch { /* ignore */ }
    note = 'Exported floorplan.json (downloaded' + (copied ? ' and copied' : '') + ').';
  }
  // Discarding a draft cannot be undone, so it takes a second tap.
  let confirming = $state(false);
  $effect(() => { void floorplan.editing; void floorplan.edited; confirming = false; });
  function discard() {
    if (floorplan.edited && !confirming) { confirming = true; return; }
    confirming = false; void resetDefault();
  }
  const focusNow = (node: HTMLElement) => { node.focus({ preventScroll: true }); };
  function retry() { floorplan.error = ''; if (doc && floor) void floorplan.ensureSvg(floor.svg); else void floorplan.load(); }
  async function resetDefault() { await floorplan.resetToDefault(); selDev = null; selShape = null; selOpen = null; note = floorplan.source === 'host' ? 'Back to the plan saved on the host.' : 'Back to the shipped floorplan.json.'; }
  async function saveToHost() {
    note = 'Saving to the host...';
    try { const rev = await floorplan.saveToHost(); selDev = null; selShape = null; selOpen = null; note = 'Saved to the host (revision ' + rev + '). Every panel reloads it.'; }
    catch (e) { note = 'Save failed: ' + (e instanceof Error ? e.message : String(e)); }
  }
</script>

<svelte:window onkeydown={onkey} />

<div class="fp">
  {#if floorplan.error && !doc}
    <div class="card empty">Floor plan could not be loaded: {floorplan.error}<button class="btn retry" onclick={retry}>Retry</button></div>
  {:else if !doc || !floor}
    <div class="card empty">Loading the floor plan...</div>
  {:else}
    <div class="hud" role="toolbar" aria-label="Plan tools">
      {#if editing && m && m.warnings.length > 0}<span class="pill warn">{m.warnings.length} unmatched</span>{/if}
      {#if floorplan.edited}<span class="pill">Unsaved draft</span>{/if}
      {#if floorplan.stale}<span class="pill warn">Newer plan on the host</span>{/if}
      {#if floorplan.source === 'sample'}<span class="pill">Sample plan (host not reachable)</span>{/if}
    </div>
    {#if multi}
      <div class="tools">
        <button class="round" aria-label="Fit the plan" onclick={() => view?.reset()}><Icon name="plan" /></button>
      </div>
    {/if}

    <div class="stage">
      <div class="vwrap" class:reserve={multi && vwW < 720} bind:clientWidth={vwW}>
        <div class="slides">
          {#key floor.id}
            <div class="slide" in:fly={{ y: floorplan.slide * 140, duration: floorSlideMs() }} out:fly={{ y: -floorplan.slide * 140, duration: floorSlideMs() }}
              onoutrostart={(e) => { (e.currentTarget as HTMLElement).style.pointerEvents = 'none'; }}>
              {#if floorplan.svgs[floor.svg] === undefined}
                <div class="card empty">{floorplan.error || 'Loading ' + floor.name + '...'}{#if floorplan.error}<button class="btn retry" onclick={retry}>Retry</button>{/if}</div>
              {:else}
                <FloorPlanView bind:this={views[floor.id]} {floor} svgText={floorplan.svgs[floor.svg]} data={d} rooms={m?.rooms ?? []} devices={m?.devices ?? []} openings={doc.openings ?? []} openingMode="home"
                  {editing} selectedShape={selShape} selectedDevice={selDev} {onroom} {ondevice} {onlong} {onmove} {onmovepoint} onlinked={(x) => ui.open(x)} onopening={editing ? (i) => { selOpen = i; selDev = null; selShape = null; } : undefined} selectedOpening={selOpen} tempMode={ui.fpTemp} onempty={() => { if (editing) { selDev = null; selShape = null; selOpen = null; } }}
                  onswipe={multi ? step : undefined} {canGo} highlightRoom={ui.inlineRoom && !editing && (ui.studioShell || !ui.panelCollapsed || ui.foldAxis !== null) ? ui.selectedRoom : null} />
              {/if}
            </div>
          {/key}
        </div>
        {#if multi}
          <div class="indwrap"><FloorIndicator {items} onpick={goFloor} onlong={() => setEditing(!editing)} /></div>
          {#if label}<div class="flabel" role="status" data-testid="floor-label">{label}</div>{/if}
        {/if}
      </div>
      {#if editing}
        <aside class="card edit" aria-label="Edit floor plan">
          <div class="card-title"><Icon name="edit" /><span class="grow">Edit floor plan</span><button class="btn primary" data-testid="edit-done" onclick={() => setEditing(false)}>Done editing</button></div>
          <div class="sect actions">
            <button class="btn primary" disabled={!store.online || floorplan.saving} onclick={saveToHost}><Icon name="download" />{floorplan.saving ? 'Saving...' : 'Save to host'}</button>
            <button class="btn" onclick={exportJson}><Icon name="download" />Export floorplan.json</button>
            {#if confirming}
              <div class="confirm" role="group" aria-label="Confirm discard">
                <span class="small">Discard your unsaved changes to the plan? This cannot be undone.</span>
                <div class="chips">
                  <button class="btn" onclick={discard}>{floorplan.stale ? 'Discard and load the newer plan' : 'Discard changes'}</button>
                  <button class="btn primary" use:focusNow onclick={() => (confirming = false)}>Keep editing</button>
                </div>
              </div>
            {:else}
              <button class="btn" onclick={discard}>{floorplan.stale ? 'Discard edits and load the newer plan' : 'Discard edits'}</button>
            {/if}
            {#if note}<span class="hint small">{note}</span>{/if}
          </div>

          {#if selDev !== null && doc.devices[selDev]}
            {@const sd = doc.devices[selDev]}
            <div class="sect">
              <b>{sd.name}</b><span class="hint small">{sd.kind}{sd.room ? ' · ' + sd.room : ''} · drag it on the plan</span>
              {#if sd.kind === 'light'}
                {@const strip = isStripDevice(sd)}
                <div class="chips" role="group" aria-label="Style">
                  <button class="chip" class:active={!strip} aria-pressed={!strip} onclick={() => floorplan.set(setDeviceIcon(doc, selDev!, 'bulb'))}>Icon</button>
                  <button class="chip" class:active={strip} aria-pressed={strip} onclick={() => floorplan.set(setDeviceIcon(doc, selDev!, 'strip'))}>Strip line</button>
                </div>
                {#if strip}
                  <span class="hint small">Drag endpoints to reshape, or drag the line to move</span>
                  <div class="chips">
                    <button class="btn" onclick={() => floorplan.set(addStripPoint(doc, selDev!))}>Add corner</button>
                    {#if stripPoints(sd).length > 2}<button class="btn" onclick={() => floorplan.set(removeStripPoint(doc, selDev!))}>Remove corner</button>{/if}
                  </div>
                {/if}
              {/if}
              <button class="btn" onclick={removeSel}><Icon name="trash" />Delete from plan</button>
            </div>
          {/if}
          {#if selShape}
            <div class="sect">
              <b>Shape {selShape}</b>
              <span class="hint small">{shapeRoom ? 'Room: ' + shapeRoom : 'Not assigned to a room'}</span>
              <div class="chips">
                {#each d.rooms as r (r.id)}
                  <button class="btn" class:selected={shapeRoom.toLowerCase() === r.name.toLowerCase()} onclick={() => assign(r.name)}>{r.name}</button>
                {/each}
              </div>
              {#if shapeRoom}<button class="btn" onclick={unassign}>Clear room</button>{/if}
            </div>
          {/if}
          {#if selOpen !== null && doc.openings?.[selOpen]}
            {@const so = doc.openings[selOpen]}
            {@const kind = so.type === 'door-exterior' || so.type === 'door-interior' ? 'lock' : so.type === 'door-bifold' ? null : 'cover'}
            {@const linked = kind === 'lock' ? matchLock(so, d.locks) : kind === 'cover' ? matchCover(so, d.covers) : undefined}
            {@const named = kind ? so[kind] || so[`${kind}Entity`] : ''}
            <div class="sect" data-testid="edit-opening">
              <b>{so.label || so.sensor || TYPE_LABEL[so.type]}</b>
              <span class="hint small">{TYPE_LABEL[so.type]}{named && !linked ? ' · linked to "' + named + '", which is not in the home system' : ''}</span>
              {#if kind}
                {@const choices = kind === 'lock' ? d.locks : d.covers}
                <span class="small">{kind === 'lock' ? 'Door lock' : so.type === 'door-garage' ? 'Garage door' : 'Shade'}</span>
                <div class="chips" role="group" aria-label={kind === 'lock' ? 'Door lock' : 'Shade or garage door'}>
                  <button class="chip" class:active={!named} aria-pressed={!named} onclick={() => floorplan.set(linkOpening(doc, selOpen!, kind, null))}>None</button>
                  {#each choices as x (x.id)}
                    <button class="chip" class:active={linked?.id === x.id} aria-pressed={linked?.id === x.id} onclick={() => floorplan.set(linkOpening(doc, selOpen!, kind, x))}><Icon name={kind === 'lock' ? 'lock' : so.type === 'door-garage' ? 'garage' : 'shade'} size="sm" />{x.name}</button>
                  {/each}
                </div>
                {#if choices.length === 0}<span class="hint small">{kind === 'lock' ? 'No door locks in the home system.' : 'No shades or garage doors in the home system.'}</span>{/if}
              {/if}
              <span class="hint small">Doors and windows are added, moved and linked to sensors in the admin page.</span>
            </div>
          {/if}
          {#if selDev === null && !selShape && selOpen === null}<div class="hint small">Tap an icon to move or delete it, a door to link its lock, or a room shape to assign a home system room.</div>{/if}

          <div class="sect">
            <b>Add to plan</b>
            {#if free}
              {#if free.lights.length + free.fans.length + free.covers.length + free.locks.length + free.media.length + free.scenes.length + free.thermostats.length === 0}<span class="hint small">Everything is placed.</span>{/if}
              <div class="kinds" role="group" aria-label="Kind">
                {#each [['light', 'Lights', 'bulb'], ['fan', 'Fans', 'fan'], ['shade', 'Shades', 'shade'], ['lock', 'Locks', 'lock'], ['media', 'Media', 'speaker'], ['thermostat', 'Climate', 'thermo'], ['scene', 'Scenes', 'scene']] as [k, label, icon] (k)}
                  <button class="kind" aria-pressed={addKind === k} class:on={addKind === k} onclick={() => (addKind = k as AddKind)}><Icon name={icon} size="sm" />{label}<span class="n">{addCounts[k as AddKind]}</span></button>
                {/each}
              </div>
              <input class="filter" type="search" placeholder="Filter by name or room" aria-label="Filter by name or room" bind:value={addQuery} />
              <div class="chips">
                {#if addKind === 'light'}{#each free.lights.filter((l) => addMatch(l.name, roomName(l.roomId))) as l (l.id)}<button class="btn" onclick={() => place('light', l.name)}><Icon name="bulb" size="sm" />{l.name}</button>{/each}{/if}
                {#if addKind === 'fan'}{#each free.fans.filter((x) => addMatch(x.name, roomName(x.roomId))) as x (x.id)}<button class="btn" onclick={() => place('fan', x.name, roomName(x.roomId))}><Icon name="fan" size="sm" />{x.name} · {roomName(x.roomId)}</button>{/each}{/if}
                {#if addKind === 'shade'}{#each free.covers.filter((x) => addMatch(x.name, roomName(x.roomId))) as x (x.id)}<button class="btn" onclick={() => place('shade', x.name, roomName(x.roomId))}><Icon name={coverIcon(x)} size="sm" />{x.name} · {roomName(x.roomId)}</button>{/each}{/if}
                {#if addKind === 'lock'}{#each free.locks.filter((x) => addMatch(x.name, roomName(x.roomId))) as x (x.id)}<button class="btn" onclick={() => place('lock', x.name, roomName(x.roomId))}><Icon name="lock" size="sm" />{x.name} · {roomName(x.roomId)}</button>{/each}{/if}
                {#if addKind === 'media'}{#each free.media.filter((x) => addMatch(x.name)) as x (x.id)}<button class="btn" onclick={() => place('media', x.name)}><Icon name="speaker" size="sm" />{x.name}</button>{/each}{/if}
                {#if addKind === 'thermostat'}{#each free.thermostats.filter((x) => addMatch(x.name, roomName(x.roomId))) as x (x.id)}<button class="btn" onclick={() => place('thermostat', x.name)}><Icon name="thermo" size="sm" />{x.name}</button>{/each}{/if}
                {#if addKind === 'scene'}{#each free.scenes.filter((x) => addMatch(x.name, roomName(x.roomId))) as x (x.id)}<button class="btn" onclick={() => place('scene', x.name, roomName(x.roomId))}><Icon name="scene" size="sm" />{x.name} · {roomName(x.roomId)}</button>{/each}{/if}
              </div>
            {/if}
          </div>

          <div class="sect">
            <b>Unmatched entries</b>
            {#if m && m.warnings.length > 0}
              <ul class="warns">{#each m.warnings as w (w.kind + w.index)}<li>{w.text}</li>{/each}</ul>
            {:else}<span class="hint small">All entries match the home system.</span>{/if}
          </div>
        </aside>
      {/if}
    </div>
  {/if}
</div>

<style>
  .fp { flex: 1; min-height: 0; position: relative; display: flex; flex-direction: column; }
  .hud { position: absolute; left: 16px; top: 14px; z-index: 5; display: flex; align-items: center; gap: var(--s2); flex-wrap: wrap; max-width: calc(100% - 100px); }
  .tools { position: absolute; left: 16px; bottom: 16px; z-index: 5; display: flex; gap: 12px; }
  @media (max-width: 900px) { .tools { bottom: 92px; } .hud { max-width: calc(100% - 90px); } }
  :global(.app.native) .tools { bottom: 16px; }   /* no bottom nav of ours below the plan */
  .stage { flex: 1; min-height: 0; display: flex; gap: var(--s3); }
  .slides { position: relative; flex: 1; min-width: 0; overflow: hidden; }
  .slide { position: absolute; inset: 0; display: flex; }
  /* level indicator: right edge of the plan area, vertically centred (clear of the Rooms | Plan header, the round buttons top right and the bottom nav) */
  .indwrap { position: absolute; right: 10px; top: 50%; transform: translateY(-50%); z-index: 6; }
  .flabel { position: absolute; right: 72px; top: 50%; transform: translateY(-50%); z-index: 6; max-width: 55%; padding: 8px 16px; border-radius: 20px; font-size: 16px; font-weight: 500; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; pointer-events: none;
    background: var(--glass-sheen), var(--glass-3); box-shadow: inset 0 1px 0 var(--glass-hi), inset 0 0 0 1px var(--glass-edge); animation: flabel .2s ease-out; }
  @keyframes flabel { from { opacity: 0; } }
  :global(html.lowpower) .flabel { animation: none; }
  .vwrap.reserve .slides { margin-right: 64px; }
  .vwrap { position: relative; flex: 1; min-width: 0; display: flex; padding: 8px 8px 8px 0; }
  .edit { width: 340px; flex: none; overflow-y: auto; margin: 8px 64px 8px 0; color: var(--ink); background: linear-gradient(var(--popup), var(--popup)), var(--canvas); box-shadow: inset 0 0 0 1px var(--glass-edge); }
  .sect { display: flex; flex-direction: column; gap: var(--s2); padding-top: var(--s3); border-top: 1px solid var(--hairline); }
  .chips { display: flex; flex-wrap: wrap; gap: var(--s2); }
  .chips .btn { min-height: 44px; }
  .warns { margin: 0; padding-left: 18px; color: var(--warn); font-size: var(--fs-small); }
  /* Save stays in view above the long Add to plan list */
  .edit .actions { position: sticky; top: -16px; z-index: 2; padding: 10px 0; margin-top: -4px; background: linear-gradient(var(--popup), var(--popup)), var(--canvas); box-shadow: 0 8px 12px -8px rgba(0,0,0,.4); }
  .kinds { display: grid; grid-template-columns: repeat(4, 1fr); gap: 4px; padding: 3px; border-radius: 14px; background: var(--input); }
  .kind { display: flex; flex-direction: column; align-items: center; gap: 2px; min-height: 52px; padding: 6px 2px; border: 0; border-radius: 11px; background: transparent; color: inherit; font: inherit; font-size: 12px; }
  .kind.on { background: var(--btn-hover); box-shadow: inset 0 0 0 1.5px var(--accent); font-weight: 600; }
  .kind .n { font-size: 11px; opacity: .8; }
  .filter { width: 100%; min-height: 44px; padding: 0 14px; border: 0; border-radius: 12px; background: var(--input); color: inherit; font: inherit; }
  .confirm { display: flex; flex-direction: column; gap: var(--s2); }
  .retry { margin-left: var(--s3); color: var(--ink); }
  @media (prefers-reduced-motion: reduce) { .flabel { animation: none; } }
</style>
