<script lang="ts">
  // Devices page (reference 11): tile grid per room, with a filter per kind of device (`?type=`, else the last choice of this device). Tap a light to toggle it, hold for its slider; thermostats and media rooms open their popup.
  import Icon from '../components/Icon.svelte';
  import CoverTile from '../components/CoverTile.svelte';
  import Tile from '../components/Tile.svelte';
  import SwitchTile from '../components/SwitchTile.svelte';
  import LockTile from '../components/LockTile.svelte';
  import { native, foldBox } from '../lib/native.svelte';
  import { store } from '../lib/store.svelte';
  import { actionState } from '../lib/actions';
  import { ui } from '../lib/ui.svelte';
  import { favourites } from '../lib/favourites.svelte';
  import { fanStateText, fmtTemp, modeLabel, sourceName } from '../lib/model';
  import { DEVICES_FILTER_KEY, availableFilters, deviceSections, resolveDeviceFilter, type DeviceFilter, type DeviceSection } from '../lib/devices-filter';

  const d = $derived(store.data);
  const filters = $derived(availableFilters(d));
  let stored = $state<string | null>(null);
  try { stored = localStorage.getItem(DEVICES_FILTER_KEY); } catch { /* storage may be blocked */ }
  const filter = $derived(resolveDeviceFilter(store.route.type, stored, filters));
  const sections = $derived(deviceSections(d, filter));
  /** With a fold the rooms are split over its two pages, in order and about equally long; without one they are one list. */
  const pages = $derived(native.axis ? halves(sections) : [sections]);
  function halves(all: DeviceSection[]): DeviceSection[][] {
    const size = all.map((s) => 1 + Math.ceil((s.count - s.switches.length) / 3) * 2 + s.switches.length);   // in half tiles: the room name, rows of three tiles, switch rows
    const total = size.reduce((a, b) => a + b, 0);
    let cut = 0, sum = 0;
    while (cut < all.length && (cut === 0 || sum + size[cut] / 2 <= total / 2)) sum += size[cut++];
    return [all.slice(0, cut), all.slice(cut)];
  }
  /** Remembers the choice and puts it in the address (without a history entry per tap), where it would otherwise lose to an older `?type=`. */
  function pick(f: DeviceFilter) {
    stored = f;
    try { localStorage.setItem(DEVICES_FILTER_KEY, f); } catch { /* ignore */ }
    store.route = { page: 'devices', type: f };
    history.replaceState(history.state, '', '#/devices?type=' + f);
  }
  /** Keeps the selected chip in view where the row scrolls. */
  function reveal(node: HTMLElement, active: boolean) {
    const show = (on: boolean) => { if (on) node.scrollIntoView({ block: 'nearest', inline: 'center' }); };
    show(active);
    return { update: show };
  }
  const lightState = (l: { on: boolean; level: number; online: boolean; dimmable?: boolean }) => (!l.online ? 'Offline' : !l.on ? 'Off' : l.dimmable === false || l.level >= 0.995 ? 'On' : Math.round(l.level * 100) + ' %');
</script>

<div class="page-head"><h1>Devices</h1></div>
{#if !d.loaded}
  <div class="card empty">Loading the house from the host...</div>
{:else if sections.length === 0}
  <div class="card empty">Nothing in the home system yet.</div>
{:else}
  <div class="fold2" use:foldBox={{ fold: native.fold }}>
  {#each pages as list, i (i)}
  <div class="fpane">
  {#if i === 0 && filters.length > 1}
    <div class="filters" role="group" aria-label="Show devices" data-testid="devices-filter">
      {#each filters as f (f.id)}
        <button class="chip" class:active={filter === f.id} aria-pressed={filter === f.id} aria-label="{f.label}, {f.count}" data-filter={f.id} use:reveal={filter === f.id} onclick={() => pick(f.id)}>
          <Icon name={f.icon} size="sm" />{f.label}<span class="ct">{f.count}</span>
        </button>
      {/each}
    </div>
  {/if}
  <div class="secs">
    {#each list as s (s.room.id)}
      <section class="sec" aria-label={s.room.name}>
        <button class="sh" onclick={() => ui.open({ t: 'room', roomId: s.room.id })} aria-label="{s.room.name} room">{s.room.name}<Icon name="chevron" size="sm" /></button>
        {#if s.count > s.switches.length}<div class="grid" style="--n: {Math.min(s.count - s.switches.length, 5)}">
          {#each s.lights as l (l.id)}
            <Tile toggle icon="bulb" name={l.name} state={lightState(l)} on={l.online && l.on} dim={!l.online} disabled={!store.online} fav={favourites.has({ k: 'light', id: l.id })} onclick={() => store.toggleLight(l.id)} onlong={() => ui.open({ t: 'light', id: l.id })} />
          {/each}
          {#each s.fans as f (f.id)}
            <Tile icon="fan" name={f.name} state={fanStateText(f)} on={f.online && f.on} dim={!f.online} disabled={!store.online} onclick={() => ui.open({ t: 'fan', id: f.id })} />
          {/each}
          {#each s.locks as l (l.id)}<LockTile lock={l} grid />{/each}
          {#each s.covers as c (c.id)}<CoverTile cover={c} />{/each}
          {#each s.thermostats as t (t.id)}
            <Tile icon="thermo" name={t.name} state="{fmtTemp(t.currentTemp, t.units)}{t.mode ? ' · ' + modeLabel(t.mode) : ''}" on={t.online && t.mode !== '' && t.mode !== 'off'} dim={!t.online} onclick={() => ui.open({ t: 'thermostat', id: t.id })} />
          {/each}
          {#each s.media as m (m.id)}
            <Tile icon={m.deviceClass === 'tv' ? 'tv' : 'speaker'} name={m.name} state={m.power === 'on' ? sourceName(m) || 'On' : 'Off'} on={m.power === 'on'} onclick={() => ui.open({ t: 'media', id: m.id })} />
          {/each}
          {#each s.scenes as sc (sc.id)}
            <Tile icon="scene" name={sc.name} state={store.armedScene === sc.id ? 'Tap again to confirm' : actionState(sc)} on={sc.active || !!sc.running} disabled={!store.online} fav={favourites.has({ k: 'scene', id: sc.id })} onclick={() => store.tapScene(sc.id)} onlong={() => favourites.toggle({ k: 'scene', id: sc.id })} />
          {/each}
        </div>{/if}
        {#if s.switches.length > 0}<div class="sws" role="group" aria-label="Switches">{#each s.switches as w (w.id)}<SwitchTile sw={w} />{/each}</div>{/if}
      </section>
    {/each}
  </div>
  </div>
  {/each}
  </div>
{/if}

<style>
  /* chips wrap where there is room; on phones and on one page of a fold they are one row that scrolls sideways */
  .filters { flex: none; display: flex; flex-wrap: wrap; gap: 8px; min-width: 0; }
  .filters .chip { flex: none; padding: 0 14px; }
  .ct { font-size: 12px; color: var(--muted); font-variant-numeric: tabular-nums; }
  :global(:is(html[data-form^="phone"], html[data-fold])) .filters { flex-wrap: nowrap; overflow-x: auto; overflow-y: hidden; padding: 2px; scroll-padding: 2px; scrollbar-width: none; scroll-snap-type: x proximity; overscroll-behavior-x: contain; -webkit-overflow-scrolling: touch; }
  :global(:is(html[data-form^="phone"], html[data-fold])) .filters::-webkit-scrollbar { display: none; }
  .filters .chip { scroll-snap-align: start; }
  /* flex: none: in the column flex of .content the sections must not be shrunk to the viewport (Safari then lets rows overlap) */
  .secs { flex: none; display: flex; flex-wrap: wrap; gap: 28px 44px; align-items: flex-start; }
  .sec { display: flex; flex-direction: column; gap: 10px; }
  .sh { align-self: flex-start; display: flex; align-items: center; gap: 4px; min-height: 44px; padding: 0 10px 0 0; border: 0; background: none; color: var(--ink); font-size: 17px; font-weight: 500; cursor: pointer; }
  .sh :global(.icon) { opacity: .5; }
  .sec { min-width: 0; }
  :global(html[data-fold]) .secs { flex-direction: column; flex-wrap: nowrap; align-items: stretch; gap: 20px; }
  .grid { display: grid; gap: 8px; grid-template-columns: repeat(var(--n), 104px); }
  :global(html[data-fold]) .grid { grid-template-columns: repeat(auto-fill, minmax(104px, 1fr)); }
  :global(html[data-fold]) .grid > :global(.tile) { width: 100%; }
  /* switches are rows two tiles wide */
  .sws { display: flex; flex-wrap: wrap; gap: 8px; max-width: min(552px, 100%); }
  .sws > :global(.sw) { flex: 1 1 216px; max-width: 328px; }
  :global(html[data-form^="phone"]) .sws > :global(.sw) { max-width: 100%; }
</style>
