<script lang="ts">
  import { onMount } from 'svelte';
  import Icon from '../components/Icon.svelte';
  import { store } from '../lib/store.svelte';
  import { ui } from '../lib/ui.svelte';
  import { floorplan } from '../lib/floorplan/floorplan.svelte';
  import FloorPlanView from '../lib/floorplan/FloorPlanView.svelte';
  import { matchAll, unplaced } from '../lib/floorplan/match';
  import { addDevice, assignRoom, deleteDevice, moveDevice, serializeDoc, unassignRoom } from '../lib/floorplan/edit';
  import type { DeviceKind } from '../lib/floorplan/types';

  const d = $derived(store.data);
  const doc = $derived(floorplan.doc);
  const floor = $derived(doc?.floors.find((f) => f.id === floorplan.floorId) ?? doc?.floors[0]);
  const m = $derived(doc ? matchAll(doc, d) : null);
  const free = $derived(doc && m ? unplaced(doc, d, m.devices) : null);
  const editing = $derived(floorplan.editing);
  const roomName = (id: number) => d.rooms.find((r) => r.id === id)?.name ?? '';
  let selDev = $state<number | null>(null);
  let selShape = $state<string | null>(null);
  let note = $state('');
  // Add to plan filter: one kind at a time plus a name / room search, so the list stays short
  type AddKind = 'light' | 'media' | 'thermostat' | 'scene';
  let addKind = $state<AddKind>('light');
  let addQuery = $state('');
  const addMatch = (...parts: string[]) => { const q = addQuery.trim().toLowerCase(); return !q || parts.some((x) => (x ?? '').toLowerCase().includes(q)); };
  const addCounts = $derived(free ? { light: free.lights.length, media: free.media.length, thermostat: free.thermostats.length, scene: free.scenes.length } : { light: 0, media: 0, thermostat: 0, scene: 0 });
  let view: FloorPlanView | undefined = $state();

  onMount(() => { void floorplan.load(); });

  function setEditing(on: boolean) { floorplan.editing = on; ui.close(); selDev = null; selShape = null; note = ''; }

  // long-press on a floor tab toggles edit mode
  let tabTimer: ReturnType<typeof setTimeout> | null = null; let tabLong = false;
  function tabDown() { tabLong = false; tabTimer = setTimeout(() => { tabLong = true; setEditing(!editing); }, 700); }
  function tabUp() { if (tabTimer) clearTimeout(tabTimer); tabTimer = null; }
  function pickFloor(id: string) { if (tabLong) { tabLong = false; return; } floorplan.floorId = id; ui.close(); selDev = null; selShape = null; }

  function onroom(shapeId: string, room: { roomId: number | null } | undefined) {
    if (editing) { selShape = shapeId; selDev = null; return; }
    if (room?.roomId != null) ui.open({ t: 'room', roomId: room.roomId });
  }
  function ondevice(index: number) {
    const dev = m?.devices.find((x) => x.index === index);
    if (!dev) return;
    if (editing) { selDev = index; selShape = null; return; }
    if (dev.id === null) return;
    if (dev.map.kind === 'media') ui.open({ t: 'media', id: dev.id });
    else if (dev.map.kind === 'thermostat') ui.open({ t: 'thermostat', id: dev.id });
    else if (!store.online) return;
    else if (dev.map.kind === 'light') store.toggleLight(dev.id);
    else if (dev.map.kind === 'scene') store.recallScene(dev.id);
  }
  function onlong(index: number) {
    const dev = m?.devices.find((x) => x.index === index);
    if (dev?.map.kind === 'light' && dev.id !== null) ui.open({ t: 'light', id: dev.id });
  }
  function onmove(index: number, x: number, y: number) { if (doc) floorplan.set(moveDevice(doc, index, x, y)); }

  // ---- edit actions ----
  function place(kind: DeviceKind, name: string, room?: string) {
    if (!doc || !floor) return;
    const c = view?.centerSvg() ?? { x: 500, y: 320 };
    floorplan.set(addDevice(doc, { kind, name, ...(room ? { room } : {}), x: Math.round(c.x), y: Math.round(c.y), floorId: floor.id }));
    selDev = doc.devices.length; selShape = null;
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
  async function resetDefault() { await floorplan.resetToDefault(); selDev = null; selShape = null; note = floorplan.source === 'host' ? 'Back to the plan saved on the host.' : 'Back to the shipped floorplan.json.'; }
  async function saveToHost() {
    note = 'Saving to the host...';
    try { const rev = await floorplan.saveToHost(); selDev = null; selShape = null; note = 'Saved to the host (revision ' + rev + '). Every panel reloads it.'; }
    catch (e) { note = 'Save failed: ' + (e instanceof Error ? e.message : String(e)); }
  }
</script>

<div class="fp">
  {#if floorplan.error && !doc}
    <div class="card empty">Floor plan could not be loaded: {floorplan.error}</div>
  {:else if !doc || !floor}
    <div class="card empty">Loading the floor plan...</div>
  {:else}
    <div class="hud" role="toolbar" aria-label="Plan tools">
      {#if doc.floors.length > 1}
        <div class="seg" role="tablist" aria-label="Floors">
          {#each doc.floors as f (f.id)}
            <button class="chip" role="tab" aria-selected={f.id === floor.id} class:active={f.id === floor.id}
              onpointerdown={tabDown} onpointerup={tabUp} onpointerleave={tabUp} onclick={() => pickFloor(f.id)}>{f.name}</button>
          {/each}
        </div>
      {/if}
      {#if editing && m && m.warnings.length > 0}<span class="pill warn">{m.warnings.length} unmatched</span>{/if}
      {#if floorplan.edited}<span class="pill">Unsaved draft</span>{/if}
      {#if floorplan.stale}<span class="pill warn">Newer plan on the host</span>{/if}
      {#if floorplan.source === 'sample'}<span class="pill">Sample plan (host not reachable)</span>{/if}
    </div>
    <div class="tools">
      <button class="round" aria-label="Fit the plan" onclick={() => view?.reset()}><Icon name="plan" /></button>
      <button class="round" class:on={editing} aria-pressed={editing} aria-label={editing ? 'Done editing' : 'Edit the plan'} onclick={() => setEditing(!editing)}><Icon name="edit" /></button>
    </div>

    <div class="stage">
      <div class="vwrap">
        {#if floorplan.svgs[floor.svg] === undefined}
          <div class="card empty">{floorplan.error || 'Loading ' + floor.name + '...'}</div>
        {:else}
          <FloorPlanView bind:this={view} {floor} svgText={floorplan.svgs[floor.svg]} data={d} rooms={m?.rooms ?? []} devices={m?.devices ?? []}
            {editing} selectedShape={selShape} selectedDevice={selDev} {onroom} {ondevice} {onlong} {onmove} onempty={() => { if (editing) { selDev = null; selShape = null; } }} />
        {/if}

      </div>

      {#if editing}
        <aside class="card edit" aria-label="Edit floor plan">
          <div class="card-title"><Icon name="edit" />Edit floor plan</div>
          <div class="sect actions">
            <button class="btn primary" disabled={!store.online || floorplan.saving} onclick={saveToHost}><Icon name="download" />{floorplan.saving ? 'Saving...' : 'Save to host'}</button>
            <button class="btn" onclick={exportJson}><Icon name="download" />Export floorplan.json</button>
            <button class="btn" onclick={resetDefault}>{floorplan.stale ? 'Discard edits and load the newer plan' : 'Discard edits'}</button>
            {#if note}<span class="hint small">{note}</span>{/if}
          </div>

          {#if selDev !== null && doc.devices[selDev]}
            {@const sd = doc.devices[selDev]}
            <div class="sect">
              <b>{sd.name}</b><span class="hint small">{sd.kind}{sd.room ? ' · ' + sd.room : ''} · drag it on the plan</span>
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
          {#if selDev === null && !selShape}<div class="hint small">Tap an icon to move or delete it, or tap a room shape to assign a home system room.</div>{/if}

          <div class="sect">
            <b>Add to plan</b>
            {#if free}
              {#if free.lights.length + free.media.length + free.scenes.length + free.thermostats.length === 0}<span class="hint small">Everything is placed.</span>{/if}
              <div class="kinds" role="tablist" aria-label="Kind">
                {#each [['light', 'Lights', 'bulb'], ['media', 'Media', 'speaker'], ['thermostat', 'Climate', 'thermo'], ['scene', 'Scenes', 'scene']] as [k, label, icon] (k)}
                  <button class="kind" role="tab" aria-selected={addKind === k} class:on={addKind === k} onclick={() => (addKind = k as AddKind)}><Icon name={icon} size="sm" />{label}<span class="n">{addCounts[k as AddKind]}</span></button>
                {/each}
              </div>
              <input class="filter" type="search" placeholder="Filter by name or room" aria-label="Filter by name or room" bind:value={addQuery} />
              <div class="chips">
                {#if addKind === 'light'}{#each free.lights.filter((l) => addMatch(l.name, roomName(l.roomId))) as l (l.id)}<button class="btn" onclick={() => place('light', l.name)}><Icon name="bulb" size="sm" />{l.name}</button>{/each}{/if}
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
  .stage { flex: 1; min-height: 0; display: flex; gap: var(--s3); }
  .vwrap { position: relative; flex: 1; min-width: 0; display: flex; padding: 8px 8px 8px 0; }
  .edit { width: 340px; flex: none; overflow-y: auto; margin: 8px 64px 8px 0; background: rgba(30,35,38,.94); }
  .sect { display: flex; flex-direction: column; gap: var(--s2); padding-top: var(--s3); border-top: 1px solid var(--hairline); }
  .chips { display: flex; flex-wrap: wrap; gap: var(--s2); }
  .chips .btn { min-height: 44px; }
  .warns { margin: 0; padding-left: 18px; color: var(--warn); font-size: var(--fs-small); }
  /* Save stays in view above the long Add to plan list */
  .edit .actions { position: sticky; top: -16px; z-index: 2; padding: 10px 0; margin-top: -4px; background: rgb(30,35,38); box-shadow: 0 8px 12px -6px rgba(0,0,0,.5); }
  .kinds { display: grid; grid-template-columns: repeat(4, 1fr); gap: 4px; padding: 3px; border-radius: 14px; background: rgba(255,255,255,.06); }
  .kind { display: flex; flex-direction: column; align-items: center; gap: 2px; min-height: 52px; padding: 6px 2px; border: 0; border-radius: 11px; background: transparent; color: inherit; font: inherit; font-size: 12px; }
  .kind.on { background: rgba(255,255,255,.16); font-weight: 600; }
  .kind .n { font-size: 11px; opacity: .6; }
  .filter { width: 100%; min-height: 44px; padding: 0 14px; border: 0; border-radius: 12px; background: rgba(255,255,255,.08); color: inherit; font: inherit; }
</style>
