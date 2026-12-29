<script lang="ts">
  // Devices page (reference 11): tile grid per room. Tap a light to toggle it, hold for its slider; thermostats and media rooms open their popup.
  import Icon from '../components/Icon.svelte';
  import CoverTile from '../components/CoverTile.svelte';
  import Tile from '../components/Tile.svelte';
  import LockTile from '../components/LockTile.svelte';
  import { store } from '../lib/store.svelte';
  import { actionState } from '../lib/actions';
  import { ui } from '../lib/ui.svelte';
  import { favourites } from '../lib/favourites.svelte';
  import { fanStateText, fmtTemp, modeLabel, sourceName } from '../lib/model';

  const d = $derived(store.data);
  const sections = $derived(d.rooms.map((r) => ({
    r,
    lights: d.lights.filter((x) => x.roomId === r.id),
    fans: d.fans.filter((x) => x.roomId === r.id),
    locks: d.locks.filter((x) => x.roomId === r.id),
    covers: d.covers.filter((x) => x.roomId === r.id),
    thermos: d.thermostats.filter((x) => x.roomId === r.id),
    media: d.media.filter((x) => x.roomId === r.id),
    scenes: d.scenes.filter((x) => x.roomId === r.id),
  })).map((s) => ({ ...s, n: s.lights.length + s.fans.length + s.locks.length + s.covers.length + s.thermos.length + s.media.length + s.scenes.length })).filter((s) => s.n > 0));
  const lightState = (l: { on: boolean; level: number; online: boolean; dimmable?: boolean }) => (!l.online ? 'Offline' : !l.on ? 'Off' : l.dimmable === false || l.level >= 0.995 ? 'On' : Math.round(l.level * 100) + ' %');
</script>

<div class="page-head"><h1>Devices</h1></div>
{#if !d.loaded}
  <div class="card empty">Loading the house from the host...</div>
{:else if sections.length === 0}
  <div class="card empty">Nothing in the home system yet.</div>
{:else}
  <div class="secs">
    {#each sections as s (s.r.id)}
      <section class="sec" aria-label={s.r.name}>
        <button class="sh" onclick={() => ui.open({ t: 'room', roomId: s.r.id })} aria-label="{s.r.name} room">{s.r.name}<Icon name="chevron" size="sm" /></button>
        <div class="grid" style="--n: {Math.min(s.n, 5)}">
          {#each s.lights as l (l.id)}
            <Tile toggle icon="bulb" name={l.name} state={lightState(l)} on={l.online && l.on} dim={!l.online} disabled={!store.online} fav={favourites.has({ k: 'light', id: l.id })} onclick={() => store.toggleLight(l.id)} onlong={() => ui.open({ t: 'light', id: l.id })} />
          {/each}
          {#each s.fans as f (f.id)}
            <Tile icon="fan" name={f.name} state={fanStateText(f)} on={f.online && f.on} dim={!f.online} disabled={!store.online} onclick={() => ui.open({ t: 'fan', id: f.id })} />
          {/each}
          {#each s.locks as l (l.id)}<LockTile lock={l} grid />{/each}
          {#each s.covers as c (c.id)}<CoverTile cover={c} />{/each}
          {#each s.thermos as t (t.id)}
            <Tile icon="thermo" name={t.name} state="{fmtTemp(t.currentTemp, t.units)}{t.mode ? ' · ' + modeLabel(t.mode) : ''}" on={t.online && t.mode !== '' && t.mode !== 'off'} dim={!t.online} onclick={() => ui.open({ t: 'thermostat', id: t.id })} />
          {/each}
          {#each s.media as m (m.id)}
            <Tile icon={m.deviceClass === 'tv' ? 'tv' : 'speaker'} name={m.name} state={m.power === 'on' ? sourceName(m) || 'On' : 'Off'} on={m.power === 'on'} onclick={() => ui.open({ t: 'media', id: m.id })} />
          {/each}
          {#each s.scenes as sc (sc.id)}
            <Tile icon="scene" name={sc.name} state={store.armedScene === sc.id ? 'Tap again to confirm' : actionState(sc)} on={sc.active || !!sc.running} disabled={!store.online} fav={favourites.has({ k: 'scene', id: sc.id })} onclick={() => store.tapScene(sc.id)} onlong={() => favourites.toggle({ k: 'scene', id: sc.id })} />
          {/each}
        </div>
      </section>
    {/each}
  </div>
{/if}

<style>
  /* flex: none: in the column flex of .content the sections must not be shrunk to the viewport (Safari then lets rows overlap) */
  .secs { flex: none; display: flex; flex-wrap: wrap; gap: 28px 44px; align-items: flex-start; }
  .sec { display: flex; flex-direction: column; gap: 10px; }
  .sh { align-self: flex-start; display: flex; align-items: center; gap: 4px; min-height: 44px; padding: 0 10px 0 0; border: 0; background: none; color: var(--ink); font-size: 17px; font-weight: 500; cursor: pointer; }
  .sh :global(.icon) { opacity: .5; }
  .sec { min-width: 0; }
  .grid { display: grid; gap: 8px; grid-template-columns: repeat(var(--n), 104px); }
</style>
